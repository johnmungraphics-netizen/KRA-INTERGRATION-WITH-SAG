-- Drop existing _tremolETRTransaction table
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[_tremolETRTransaction]') AND type IN (N'U'))
DROP TABLE [dbo].[_tremolETRTransaction]

-- Create new _tremolETRTransaction table
CREATE TABLE [dbo].[_tremolETRTransaction](
    [TransactionID] [int] IDENTITY(1,1) NOT NULL,
    [ERPDocumentID] [int] NOT NULL,  -- Maps to InvNum.AutoIndex
    [DocumentNumber] [varchar](50) NULL, -- InvNum.InvNumber
    [DocumentType] [varchar](10) NOT NULL, -- 'INVOICE' or 'CREDITNOTE' 
    [DocumentDate] [date] NOT NULL,
    [CustomerName] [varchar](150) NULL,
    [CustomerPIN] [varchar](50) NULL,
    [LocationCode] [varchar](100) NULL, -- For device mapping
    [TotalExclusive] [decimal](18,2) NULL,
    [TotalTax] [decimal](18,2) NULL,
    [TotalInclusive] [decimal](18,2) NULL,
    [Status] [varchar](20) NOT NULL, -- 'PENDING', 'PROCESSING', 'COMPLETED', 'FAILED'
    [ProcessingAttempts] [int] NOT NULL DEFAULT ((0)),
    [LastAttemptTime] [datetime] NULL,
    [ErrorMessage] [varchar](500) NULL,
    [CreatedAt] [datetime] NOT NULL DEFAULT (getdate()),
    [UpdatedAt] [datetime] NULL,
    
    -- Credit Note specific fields
    [BaseInvoiceID] [int] NULL, -- Links to base invoice AutoIndex
    [BaseInvoiceNumber] [varchar](50) NULL,
    [BaseCUIN] [varchar](50) NULL, -- For credit note validation
    
    -- Fiscalization result fields
    [DeviceSerial] [varchar](50) NULL, -- Which device processed it
    [CUIN] [varchar](50) NULL, -- Receipt number from device
    [QRCodePath] [varchar](255) NULL,
    [FiscalizedAt] [datetime] NULL,
    
    CONSTRAINT [PK_tremolETRTransaction] PRIMARY KEY CLUSTERED ([TransactionID] ASC, [DocumentDate] ASC)
) ON [TremolQuarterlyPartitionScheme]([DocumentDate])

-- Create indexes
CREATE NONCLUSTERED INDEX [IX_tremolETRTransaction_ERPDocumentID] ON [dbo].[_tremolETRTransaction]
(
    [ERPDocumentID] ASC
)
INCLUDE ([Status], [CUIN], [QRCodePath], [DeviceSerial])
ON [TremolQuarterlyPartitionScheme]([DocumentDate])

CREATE NONCLUSTERED INDEX [IX_tremolETRTransaction_Status_Date] ON [dbo].[_tremolETRTransaction]
(
    [Status] ASC,
    [DocumentDate] ASC
)
INCLUDE ([ERPDocumentID], [DocumentNumber], [DeviceSerial])
ON [TremolQuarterlyPartitionScheme]([DocumentDate])

-- Drop existing trigger
IF EXISTS (SELECT * FROM sys.triggers WHERE object_id = OBJECT_ID(N'[dbo].[TR_InvNum_TremolFiscalQueue]'))
DROP TRIGGER [dbo].[TR_InvNum_TremolFiscalQueue]
GO
-- Create new trigger with enhanced data capture
CREATE TRIGGER [dbo].[TR_InvNum_TremolFiscalQueue]
    ON [dbo].[InvNum]
    AFTER INSERT, UPDATE
    AS
    BEGIN
        SET NOCOUNT ON;

        -- Only proceed if there are relevant documents (DocState = 4 and appropriate DocType)
        IF NOT EXISTS (
            SELECT 1 
            FROM inserted i
            WHERE i.DocState = 4 
            AND i.DocType IN (1, 4, 6)
        )
        BEGIN
            RETURN; -- Exit early if no relevant documents
        END

        -- Don't queue excluded customer groups
        IF EXISTS (
            SELECT 1 
            FROM inserted i
            JOIN dbo.Client c ON i.AccountID = c.DCLink
            WHERE i.DocState = 4
            AND i.DocType IN (1, 4, 6)
            AND c.ulARAcType IN ('CPW','CPR','CP','CPC','CPN','CPV','BDFV')
        )
        BEGIN
            RETURN;
        END

        -- Don't queue documents marked as DONTSIGN
        IF EXISTS (
            SELECT 1 
            FROM inserted i
            WHERE i.DocState = 4
            AND i.DocType IN (1, 4, 6)
            AND (i.ulIDCrnDontSign IS NOT NULL AND i.ulIDCrnDontSign <>'' AND i.ulIDCrnDontSign = 'DONTSIGN') 
        )
        BEGIN
            RETURN;
        END

        -- Queue eligible documents with ALL needed data, preventing duplicates
        INSERT INTO dbo._tremolETRTransaction (
            DocumentDate,
            DocumentTime,
            ERPDocumentID,
            DocumentNumber,
            DocumentType,
            CustomerName,
            CustomerPIN,
            CustomerHSCode,
            PhysicalAddress,
            PostalAddress,
            LocationCode,
            TotalExclusive,
            TotalTax,
            TotalInclusive,
            Status,
            BaseInvoiceID,
            BaseInvoiceNumber,
            BaseCUIN,
            CreatedAt
        )
        SELECT 
            i.InvDate,
            CONVERT(time, GETDATE()),
            i.AutoIndex,
            i.InvNumber,
            CASE i.DocType 
                WHEN 4 THEN 'INVOICE'
                WHEN 6 THEN 'POSINVOICE'
                WHEN 1 THEN 'CREDITNOTE'
            END,
            c.Name,
            c.Tax_Number,
            c.ucARTaxHSCode,
            CONCAT(ISNULL(c.Physical1, ''), ' ', ISNULL(c.Physical2, ''), ' ', ISNULL(c.Physical3, '')),
            CONCAT(ISNULL(c.Post1, ''), ' ', ISNULL(c.Post2, ''), ' ', ISNULL(c.Post3, '')),
            CASE i.DocType 
                WHEN 6 THEN 'SHOP' -- For shop invoices (DocType 6), always use 'SHOP'
                ELSE i.ulIDSOrdOrdLocation -- For other document types, use the original field
            END,
            i.InvTotExcl,
            i.InvTotTax,
            i.InvTotIncl,
            'PENDING',
            i.iLinkedDocID,
            i.DeliveryNote,
            i.ucIDCrnTaxInvoiceNo,
            GETDATE()
        FROM inserted i
        LEFT JOIN dbo.Client c ON i.AccountID = c.DCLink
        WHERE i.DocState = 4
        AND i.DocType IN (1, 4, 6)
        AND NOT EXISTS (
            SELECT 1 FROM dbo._tremolETRTransaction t 
            WHERE t.ERPDocumentID = i.AutoIndex
        );
    END;

-- Create optimized credit note validation procedure
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Tremol_ValidateCreditNoteComplete]') AND type in (N'P'))
DROP PROCEDURE [dbo].[Tremol_ValidateCreditNoteComplete]
GO

CREATE PROCEDURE [dbo].[Tremol_ValidateCreditNoteComplete]
    @CreditNoteId int
AS
BEGIN
    SET NOCOUNT ON;
    
    -- Get all credit note data in a single query
    DECLARE @CreditNoteData TABLE (
        DocumentID int,
        DocumentType varchar(10),
        BaseInvoiceID int,
        BaseInvoiceNumber varchar(50),
        BaseCUIN varchar(50),
        DocumentDate datetime,
        LocationCode varchar(100)
    );
    
    -- Get credit note data from our transaction table first - most efficient
    INSERT INTO @CreditNoteData
    SELECT 
        ERPDocumentID,
        DocumentType,
        BaseInvoiceID,
        BaseInvoiceNumber,
        BaseCUIN,
        DocumentDate,
        LocationCode
    FROM _tremolETRTransaction
    WHERE ERPDocumentID = @CreditNoteId;
    
    -- If not found, get from InvNum as fallback
    IF NOT EXISTS (SELECT 1 FROM @CreditNoteData)
    BEGIN
        INSERT INTO @CreditNoteData
        SELECT 
            AutoIndex,
            CASE DocType WHEN 1 THEN 'CREDITNOTE' WHEN 4 THEN 'INVOICE' WHEN 6 THEN 'POSINVOICE' ELSE 'UNKNOWN' END,
            iLinkedDocID,
            DeliveryNote,
            ucIDCrnTaxInvoiceNo,
            InvDate,
            ulIDSOrdOrdLocation
        FROM InvNum
        WHERE AutoIndex = @CreditNoteId;
    END
    
    -- Check if this is a credit note
    DECLARE @IsValid bit = 0;
    DECLARE @ValidationMessage varchar(255) = NULL;
    DECLARE @BaseDeviceNo varchar(50) = NULL;
    
    SELECT @IsValid = CASE WHEN DocumentType = 'CREDITNOTE' THEN 1 ELSE 0 END
    FROM @CreditNoteData;
    
    IF @IsValid = 0
    BEGIN
        SET @ValidationMessage = 'Document is not a credit note';
        SELECT @IsValid AS IsValid, @ValidationMessage AS ValidationMessage, @BaseDeviceNo AS BaseInvoiceDevice;
        RETURN;
    END
    
    -- Get credit note details once
    DECLARE @BaseInvoiceID int, @BaseInvoiceNumber varchar(50), @BaseCUIN varchar(50), @DocumentDate datetime;
    
    SELECT 
        @BaseInvoiceID = BaseInvoiceID,
        @BaseInvoiceNumber = BaseInvoiceNumber,
        @BaseCUIN = BaseCUIN,
        @DocumentDate = DocumentDate
    FROM @CreditNoteData;
    
    -- Check linked credit note
    IF @BaseInvoiceID IS NOT NULL AND @BaseInvoiceID > 0
    BEGIN
        -- Now check if base invoice is fiscalized - using our transaction table first
        DECLARE @BaseStatus varchar(20), @BaseDeviceCode varchar(50), @BaseInvoiceDate datetime;
        
        SELECT @BaseStatus = Status, @BaseDeviceCode = DeviceSerial, @BaseInvoiceDate = DocumentDate
        FROM _tremolETRTransaction
        WHERE ERPDocumentID = @BaseInvoiceID AND Status = 'COMPLETED';
        
        -- If not found in transaction table, check the InvNum table
        IF @BaseStatus IS NULL
        BEGIN
            SELECT 
                @BaseStatus = CASE WHEN ucIDSOrdTaxReceiptNo IS NOT NULL AND ucIDSOrdTaxReceiptNo <> '' THEN 'COMPLETED' ELSE NULL END,
                @BaseDeviceCode = ulIDSOrdOrdLocation,
                @BaseInvoiceDate = InvDate
            FROM InvNum
            WHERE AutoIndex = @BaseInvoiceID
            AND ucIDSOrdTaxReceiptNo IS NOT NULL AND ucIDSOrdTaxReceiptNo <> '';
        END
        
        -- Base invoice validation logic
        IF @BaseStatus IS NULL OR @BaseStatus <> 'COMPLETED'
        BEGIN
            SET @IsValid = 0;
            SET @ValidationMessage = 'Base invoice has not been fiscalized yet';
            SELECT @IsValid AS IsValid, @ValidationMessage AS ValidationMessage, @BaseDeviceNo AS BaseInvoiceDevice;
            RETURN;
        END
        
        -- Check 6-month window
        IF DATEDIFF(DAY, @BaseInvoiceDate, GETDATE()) > 180
        BEGIN
            SET @IsValid = 0;
            SET @ValidationMessage = 'Credit note exceeds 6-month window from base invoice';
            SELECT @IsValid AS IsValid, @ValidationMessage AS ValidationMessage, @BaseDeviceCode AS BaseInvoiceDevice;
            RETURN;
        END
        
        -- All validations passed
        SET @IsValid = 1;
        SET @BaseDeviceNo = @BaseDeviceCode;
    END
    ELSE
    BEGIN
        -- Manual credit note validation
        IF @BaseInvoiceNumber IS NULL OR @BaseInvoiceNumber = ''
        BEGIN
            SET @IsValid = 0;
            SET @ValidationMessage = 'Manual credit note is missing base invoice number reference';
            SELECT @IsValid AS IsValid, @ValidationMessage AS ValidationMessage, @BaseDeviceNo AS BaseInvoiceDevice;
            RETURN;
        END
        
        IF @BaseCUIN IS NULL OR @BaseCUIN = ''
        BEGIN
            SET @IsValid = 0;
            SET @ValidationMessage = 'Manual credit note is missing base invoice CUIN reference';
            SELECT @IsValid AS IsValid, @ValidationMessage AS ValidationMessage, @BaseDeviceNo AS BaseInvoiceDevice;
            RETURN;
        END
        
        -- Manual credit note is valid
        SET @IsValid = 1;
    END
    
    -- Return validation result
    SELECT @IsValid AS IsValid, @ValidationMessage AS ValidationMessage, @BaseDeviceNo AS BaseInvoiceDevice;
END;
GO

CREATE PROCEDURE [dbo].[Tremol_ValidateAndGetBaseInvoice]
    @CreditNoteId int
AS
BEGIN
    SET NOCOUNT ON;
    
    -- Get all credit note data in a single query
    DECLARE @CreditNoteData TABLE (
        DocumentID int,
        DocumentType varchar(10),
        BaseInvoiceID int,
        BaseInvoiceNumber varchar(50),
        BaseCUIN varchar(50),
        DocumentDate datetime,
        LocationCode varchar(100)
    );
    
    -- Try to get credit note data from transaction table first (most efficient)
    INSERT INTO @CreditNoteData
    SELECT 
        ERPDocumentID,
        DocumentType,
        BaseInvoiceID,
        BaseInvoiceNumber,
        BaseCUIN,
        DocumentDate,
        LocationCode
    FROM _tremolETRTransaction
    WHERE ERPDocumentID = @CreditNoteId;
    
    -- If not found, get from InvNum as fallback
    IF NOT EXISTS (SELECT 1 FROM @CreditNoteData)
    BEGIN
        INSERT INTO @CreditNoteData
        SELECT 
            AutoIndex,
            CASE DocType WHEN 1 THEN 'CREDITNOTE' WHEN 6 THEN 'POSINVOICE' ELSE 'INVOICE' END,
            iLinkedDocID,
            DeliveryNote,
            ucIDCrnTaxInvoiceNo,
            InvDate,
            ulIDSOrdOrdLocation
        FROM InvNum
        WHERE AutoIndex = @CreditNoteId;
    END
    
    -- Initialize result variables
    DECLARE @IsValid bit = 0;
    DECLARE @ValidationMessage varchar(255) = NULL;
    DECLARE @BaseDeviceNo varchar(50) = NULL;
    DECLARE @BaseInvoiceID int = 0;
    DECLARE @BaseCUIN varchar(50) = NULL;
    DECLARE @BaseLocation varchar(100) = NULL;
    DECLARE @BaseInvoiceDate datetime = NULL;
    
    -- Check if this is a credit note
    SELECT @IsValid = CASE WHEN DocumentType = 'CREDITNOTE' THEN 1 ELSE 0 END
    FROM @CreditNoteData;
    
    IF @IsValid = 0
    BEGIN
        SET @ValidationMessage = 'Document is not a credit note';
        SELECT 
            @IsValid AS IsValid,
            @ValidationMessage AS ValidationMessage,
            @BaseDeviceNo AS BaseDeviceNo,
            @BaseInvoiceID AS BaseInvoiceID,
            @BaseCUIN AS BaseCUIN,
            @BaseLocation AS BaseLocation,
            @BaseInvoiceDate AS BaseInvoiceDate;
        RETURN;
    END
    
    -- Get credit note details
    DECLARE @BaseInvoiceNumber varchar(50);
    
    SELECT 
        @BaseInvoiceID = BaseInvoiceID,
        @BaseInvoiceNumber = BaseInvoiceNumber,
        @BaseCUIN = BaseCUIN,
        @DocumentDate = DocumentDate
    FROM @CreditNoteData;
    
    -- Check linked credit note
    IF @BaseInvoiceID IS NOT NULL AND @BaseInvoiceID > 0
    BEGIN
        -- Check if base invoice is fiscalized - try transaction table first
        DECLARE @BaseStatus varchar(20);
        
        SELECT 
            @BaseStatus = Status, 
            @BaseDeviceNo = DeviceSerial, 
            @BaseInvoiceDate = DocumentDate,
            @BaseLocation = LocationCode
        FROM _tremolETRTransaction
        WHERE ERPDocumentID = @BaseInvoiceID AND Status = 'COMPLETED';
        
        -- If not found in transaction table, check the InvNum table
        IF @BaseStatus IS NULL
        BEGIN
            SELECT 
                @BaseStatus = CASE WHEN ucIDSOrdTaxReceiptNo IS NOT NULL AND ucIDSOrdTaxReceiptNo <> '' THEN 'COMPLETED' ELSE NULL END,
                @BaseDeviceNo = ulIDSOrdOrdLocation,
                @BaseLocation = ulIDSOrdOrdLocation,
                @BaseInvoiceDate = InvDate,
                @BaseCUIN = ucIDSOrdTaxReceiptNo
            FROM InvNum
            WHERE AutoIndex = @BaseInvoiceID
            AND ucIDSOrdTaxReceiptNo IS NOT NULL AND ucIDSOrdTaxReceiptNo <> '';
        END
        
        -- Base invoice validation
        IF @BaseStatus IS NULL OR @BaseStatus <> 'COMPLETED'
        BEGIN
            SET @IsValid = 0;
            SET @ValidationMessage = 'Base invoice has not been fiscalized yet';
            SELECT 
                @IsValid AS IsValid,
                @ValidationMessage AS ValidationMessage,
                @BaseDeviceNo AS BaseDeviceNo,
                @BaseInvoiceID AS BaseInvoiceID,
                @BaseCUIN AS BaseCUIN,
                @BaseLocation AS BaseLocation,
                @BaseInvoiceDate AS BaseInvoiceDate;
            RETURN;
        END
        
        -- Check 6-month window
        IF DATEDIFF(DAY, @BaseInvoiceDate, GETDATE()) > 180
        BEGIN
            SET @IsValid = 0;
            SET @ValidationMessage = 'Credit note exceeds 6-month window from base invoice';
            SELECT 
                @IsValid AS IsValid,
                @ValidationMessage AS ValidationMessage,
                @BaseDeviceNo AS BaseDeviceNo,
                @BaseInvoiceID AS BaseInvoiceID,
                @BaseCUIN AS BaseCUIN,
                @BaseLocation AS BaseLocation,
                @BaseInvoiceDate AS BaseInvoiceDate;
            RETURN;
        END
        
        -- All validations passed
        SET @IsValid = 1;
    END
    ELSE
    BEGIN
        -- Manual credit note validation
        IF @BaseInvoiceNumber IS NULL OR @BaseInvoiceNumber = ''
        BEGIN
            SET @IsValid = 0;
            SET @ValidationMessage = 'Manual credit note is missing base invoice number reference';
            SELECT 
                @IsValid AS IsValid,
                @ValidationMessage AS ValidationMessage,
                @BaseDeviceNo AS BaseDeviceNo,
                @BaseInvoiceID AS BaseInvoiceID,
                @BaseCUIN AS BaseCUIN,
                @BaseLocation AS BaseLocation,
                @BaseInvoiceDate AS BaseInvoiceDate;
            RETURN;
        END
        
        IF @BaseCUIN IS NULL OR @BaseCUIN = ''
        BEGIN
            SET @IsValid = 0;
            SET @ValidationMessage = 'Manual credit note is missing base invoice CUIN reference';
            SELECT 
                @IsValid AS IsValid,
                @ValidationMessage AS ValidationMessage,
                @BaseDeviceNo AS BaseDeviceNo,
                @BaseInvoiceID AS BaseInvoiceID,
                @BaseCUIN AS BaseCUIN,
                @BaseLocation AS BaseLocation,
                @BaseInvoiceDate AS BaseInvoiceDate;
            RETURN;
        END
        
        -- Try to find base invoice by invoice number for manual credit notes
        SELECT TOP 1 
            @BaseInvoiceID = AutoIndex,
            @BaseLocation = ulIDSOrdOrdLocation,
            @BaseDeviceNo = ulIDSOrdOrdLocation,
            @BaseInvoiceDate = InvDate
        FROM InvNum 
        WHERE InvNumber = @BaseInvoiceNumber
        AND DocType IN (4, 6);
        
        -- Manual credit note is valid
        SET @IsValid = 1;
    END
    
    -- Return the combined result with all information
    SELECT 
        @IsValid AS IsValid,
        @ValidationMessage AS ValidationMessage,
        @BaseDeviceNo AS BaseDeviceNo,
        @BaseInvoiceID AS BaseInvoiceID,
        @BaseCUIN AS BaseCUIN,
        @BaseLocation AS BaseLocation,
        @BaseInvoiceDate AS BaseInvoiceDate;
END;

-- Create optimized pending documents procedure
IF EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[Tremol_GetPendingDocumentsOptimized]') AND type in (N'P'))
DROP PROCEDURE [dbo].[Tremol_GetPendingDocumentsOptimized]
GO

CREATE PROCEDURE [dbo].[Tremol_GetPendingDocumentsOptimized]
    @MinimumFiscalizeDate datetime='2023-01-01',
    @BatchSize int = 50
AS
BEGIN
    SET NOCOUNT ON;
 
    SELECT TOP (@BatchSize)
        t.ERPDocumentID as Id,
        t.DocumentNumber as InvoiceNumber,
        t.ProcessingAttempts,
        CASE t.DocumentType 
            WHEN 'INVOICE' THEN 4  -- Treat all invoices as type 4 for processing
            WHEN 'POSINVOICE' THEN 6       
            WHEN 'CREDITNOTE' THEN 1
            ELSE 0
        END as DocType,
        t.DocumentDate as InvoiceDate,
        1 as TaxInclusive, -- Default value
        t.TotalExclusive as TotalExcl,
        t.TotalTax as TotalTax,
        t.TotalInclusive as TotalIncl,
        t.LocationCode as Location,
        t.CustomerPIN as CustomerPIN,
        t.CustomerName as CustomerName,
        t.BaseInvoiceID as iLinkedDocID,
        t.BaseInvoiceNumber as DeliveryNote,
        t.BaseCUIN as BaseCUIN,
        t.TransactionID as ETRTransactionId,
        NULL as LinkedInvoiceDevice
    FROM _tremolETRTransaction t
    WHERE t.Status = 'PENDING' OR  t.Status= 'SKIPPED'
    AND t.DocumentDate >= @MinimumFiscalizeDate
    ORDER BY t.DocumentDate;
END;
GO