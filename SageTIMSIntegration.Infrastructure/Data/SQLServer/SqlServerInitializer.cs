using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace SageTIMSIntegration.Infrastructure.Data.SQLServer
{
    public class SqlServerInitializer
    {
        private readonly string _connectionString;
        private readonly ILogger<SqlServerInitializer> _logger;

        public SqlServerInitializer(string connectionString, ILogger<SqlServerInitializer> logger)
        {
            _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task InitializeDatabase(bool forceRecreate = false)
        {
            _logger.LogInformation("Initializing SQL Server database objects...");

            try
            {
                using var connection = new SqlConnection(_connectionString);
                await connection.OpenAsync();

                // Check for table existence and create if needed
                await InitializeTables(connection, forceRecreate);

                // Check for triggers and create if needed
                await InitializeTriggers(connection, forceRecreate);

                // Check for stored procedures and create if needed
                await InitializeStoredProcedures(connection, forceRecreate);

                // Check for partition scheme and create if needed
                await InitializePartitioning(connection);

                _logger.LogInformation("SQL Server initialization completed successfully");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error initializing SQL Server database objects");
                throw;
            }
        }

        private async Task InitializeTables(SqlConnection connection, bool forceRecreate)
        {
            // Check if the main transaction table exists
            if (forceRecreate && await ObjectExists(connection, "_tremolETRTransaction", "U"))
            {
                _logger.LogWarning("Dropping existing _tremolETRTransaction table due to forceRecreate flag");
                await ExecuteNonQuery(connection, "DROP TABLE [dbo].[_tremolETRTransaction]");
            }

            if (!await ObjectExists(connection, "_tremolETRTransaction", "U"))
            {
                _logger.LogInformation("Creating _tremolETRTransaction table...");
                await CreateTremolTransactionTable(connection);
            }

            // Check if the archive table exists
            if (forceRecreate && await ObjectExists(connection, "_tremolETRTransaction_Archive", "U"))
            {
                _logger.LogWarning("Dropping existing _tremolETRTransaction_Archive table due to forceRecreate flag");
                await ExecuteNonQuery(connection, "DROP TABLE [dbo].[_tremolETRTransaction_Archive]");
            }

            if (!await ObjectExists(connection, "_tremolETRTransaction_Archive", "U"))
            {
                _logger.LogInformation("Creating _tremolETRTransaction_Archive table...");
                await CreateTremolArchiveTable(connection);
            }

            // Check if the history table exists
            if (forceRecreate && await ObjectExists(connection, "_tremolETRTransaction_History", "U"))
            {
                _logger.LogWarning("Dropping existing _tremolETRTransaction_History table due to forceRecreate flag");
                await ExecuteNonQuery(connection, "DROP TABLE [dbo].[_tremolETRTransaction_History]");
            }

            if (!await ObjectExists(connection, "_tremolETRTransaction_History", "U"))
            {
                _logger.LogInformation("Creating _tremolETRTransaction_History table...");
                await CreateTremolHistoryTable(connection);
            }
        }

        private async Task InitializeTriggers(SqlConnection connection, bool forceRecreate)
        {
            // Check if the main trigger exists
            if (forceRecreate && await ObjectExists(connection, "TR_InvNum_TremolFiscalQueue", "TR"))
            {
                _logger.LogWarning("Dropping existing TR_InvNum_TremolFiscalQueue trigger due to forceRecreate flag");
                await ExecuteNonQuery(connection, "DROP TRIGGER [dbo].[TR_InvNum_TremolFiscalQueue]");
            }

            if (!await ObjectExists(connection, "TR_InvNum_TremolFiscalQueue", "TR"))
            {
                _logger.LogInformation("Creating TR_InvNum_TremolFiscalQueue trigger...");
                await CreateInvNumTrigger(connection);
            }

            // Check if the history trigger exists
            if (forceRecreate && await ObjectExists(connection, "TR_tremolETRTransaction_History", "TR"))
            {
                _logger.LogWarning("Dropping existing TR_tremolETRTransaction_History trigger due to forceRecreate flag");
                await ExecuteNonQuery(connection, "DROP TRIGGER [dbo].[TR_tremolETRTransaction_History]");
            }

            if (!await ObjectExists(connection, "TR_tremolETRTransaction_History", "TR"))
            {
                _logger.LogInformation("Creating TR_tremolETRTransaction_History trigger...");
                await CreateHistoryTrigger(connection);
            }
        }

        private async Task InitializeStoredProcedures(SqlConnection connection, bool forceRecreate)
        {
            // Create or replace stored procedures
            await CreateStoredProcedureIfNeeded(connection, "Tremol_GetPendingFiscalization", forceRecreate);
            await CreateStoredProcedureIfNeeded(connection, "Tremol_ValidateCreditNote", forceRecreate);
            await CreateStoredProcedureIfNeeded(connection, "Tremol_ValidateCreditNoteComplete", forceRecreate);
            await CreateStoredProcedureIfNeeded(connection, "Tremol_ValidateAndGetBaseInvoice", forceRecreate);
            await CreateStoredProcedureIfNeeded(connection, "Tremol_UpdateFiscalizationResult", forceRecreate);
            await CreateStoredProcedureIfNeeded(connection, "Tremol_GetDocumentLines", forceRecreate);
            await CreateStoredProcedureIfNeeded(connection, "Tremol_CheckDocumentHSCodes", forceRecreate);
            await CreateStoredProcedureIfNeeded(connection, "Tremol_UpdateTransactionStatus", forceRecreate);
            await CreateStoredProcedureIfNeeded(connection, "Tremol_CheckSystemHealth", forceRecreate);
            await CreateStoredProcedureIfNeeded(connection, "Tremol_ArchiveTransactions", forceRecreate);
            await CreateStoredProcedureIfNeeded(connection, "Tremol_ResetTransaction", forceRecreate);
            await CreateStoredProcedureIfNeeded(connection, "Tremol_GetTransactionStats", forceRecreate);
            await CreateStoredProcedureIfNeeded(connection, "Tremol_AddNewPartition", forceRecreate);
        }

        private async Task CreateStoredProcedureIfNeeded(SqlConnection connection, string procedureName, bool forceRecreate)
        {
            bool exists = await ObjectExists(connection, procedureName, "P");

            if (exists && forceRecreate)
            {
                _logger.LogWarning($"Dropping existing stored procedure {procedureName} due to forceRecreate flag");
                string dropSql = $"DROP PROCEDURE [dbo].[{procedureName}]";
                await ExecuteNonQuery(connection, dropSql);
                exists = false;
            }

            if (!exists)
            {
                _logger.LogInformation($"Creating stored procedure: {procedureName}");
                string createSql = GetStoredProcedureDefinition(procedureName);
                if (!string.IsNullOrEmpty(createSql))
                {
                    await ExecuteNonQuery(connection, createSql);
                }
                else
                {
                    _logger.LogWarning($"No definition found for stored procedure: {procedureName}");
                }
            }
            else
            {
                _logger.LogInformation($"Stored procedure {procedureName} already exists, skipping creation");
            }
        }

        private async Task InitializePartitioning(SqlConnection connection)
        {
            try
            {
                // Check if partition function exists
                bool partitionFunctionExists = await ObjectExists(connection, "TremolQuarterlyPartitionFunction", "FN");

                if (!partitionFunctionExists)
                {
                    _logger.LogInformation("Creating partition function and scheme...");

                    // Create partition function
                    string createPartitionFunctionSql = @"
                    CREATE PARTITION FUNCTION TremolQuarterlyPartitionFunction (date)
                    AS RANGE RIGHT FOR VALUES (
                        '2023-01-01', '2023-04-01', '2023-07-01', '2023-10-01',
                        '2024-01-01', '2024-04-01', '2024-07-01', '2024-10-01',
                        '2025-01-01', '2025-04-01', '2025-07-01', '2025-10-01',
                        '2026-01-01', '2026-04-01', '2026-07-01', '2026-10-01'
                    );";

                    await ExecuteNonQuery(connection, createPartitionFunctionSql);

                    // Create partition scheme
                    string createPartitionSchemeSql = @"
                    CREATE PARTITION SCHEME TremolQuarterlyPartitionScheme
                    AS PARTITION TremolQuarterlyPartitionFunction
                    ALL TO ([PRIMARY]);";

                    await ExecuteNonQuery(connection, createPartitionSchemeSql);
                }
                else
                {
                    _logger.LogInformation("Partition function and scheme already exist, checking if update needed");

                    // Check if we need to add new future partition ranges
                    var lastBoundaryQuery = @"
                        SELECT CONVERT(date, MAX(p.value))
                        FROM sys.partition_functions AS f
                        JOIN sys.partition_range_values AS p ON f.function_id = p.function_id
                        WHERE f.name = 'TremolQuarterlyPartitionFunction'";

                    using var command = new SqlCommand(lastBoundaryQuery, connection);
                    var lastBoundaryResult = await command.ExecuteScalarAsync();

                    if (lastBoundaryResult != null && lastBoundaryResult != DBNull.Value)
                    {
                        var lastBoundary = (DateTime)lastBoundaryResult;
                        var currentDate = DateTime.Today;

                        // If the last boundary is less than 1 year in the future, add a new boundary
                        if (lastBoundary < currentDate.AddYears(1))
                        {
                            _logger.LogInformation("Adding new partition boundaries for future quarters");
                            await ExecuteNonQuery(connection, "EXEC [dbo].[Tremol_AddNewPartition]");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating or updating partitioning objects");
                throw;
            }
        }

        private async Task<bool> ObjectExists(SqlConnection connection, string name, string type)
        {
            string sql = "SELECT COUNT(*) FROM sys.objects WHERE name = @name AND type = @type";

            using var command = new SqlCommand(sql, connection);
            command.Parameters.AddWithValue("@name", name);
            command.Parameters.AddWithValue("@type", type);

            int count = (int)await command.ExecuteScalarAsync();
            return count > 0;
        }

        private async Task ExecuteNonQuery(SqlConnection connection, string sql)
        {
            // Split by GO to handle multiple batches
            string[] batches = sql.Split(new[] { "GO", "go", "Go" }, StringSplitOptions.RemoveEmptyEntries);

            foreach (string batch in batches)
            {
                if (!string.IsNullOrWhiteSpace(batch))
                {
                    using var command = new SqlCommand(batch.Trim(), connection);
                    try
                    {
                        await command.ExecuteNonQueryAsync();
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, $"Error executing SQL batch: {batch.Substring(0, Math.Min(100, batch.Length))}...");
                        //throw;
                    }
                }
            }
        }

        private async Task CreateTremolTransactionTable(SqlConnection connection)
        {
            string sql = @"
            CREATE TABLE [dbo].[_tremolETRTransaction](
                [TransactionID] [int] IDENTITY(1,1) NOT NULL,
                [DocumentDate] [date] NOT NULL,
                [DocumentTime] [time](7) NULL,
                [ERPDocumentID] [int] NOT NULL,
                [DocumentNumber] [varchar](50) NULL,
                [DocumentType] [varchar](10) NOT NULL,
                [CustomerName] [varchar](150) NULL,
                [CustomerPIN] [varchar](50) NULL,
                [CustomerHSCode] [varchar](50) NULL,
                [PhysicalAddress] [varchar](255) NULL,
                [PostalAddress] [varchar](255) NULL,
                [LocationCode] [varchar](100) NULL,
                [TotalExclusive] [decimal](18,2) NULL,
                [TotalTax] [decimal](18,2) NULL,
                [TotalInclusive] [decimal](18,2) NULL,
                [Status] [varchar](20) NOT NULL,
                [ProcessingAttempts] [int] NOT NULL DEFAULT ((0)),
                [LastAttemptTime] [datetime] NULL,
                [ErrorMessage] [varchar](500) NULL,
                [BaseInvoiceID] [int] NULL,
                [BaseInvoiceNumber] [varchar](50) NULL,
                [BaseCUIN] [varchar](50) NULL,
                [DeviceSerial] [varchar](50) NULL,
                [CUIN] [varchar](50) NULL,
                [QRCodePath] [varchar](255) NULL,
                [FiscalizedAt] [datetime] NULL,
                [CreatedAt] [datetime] NOT NULL DEFAULT (getdate()),
                [UpdatedAt] [datetime] NULL,
                CONSTRAINT [PK_tremolETRTransaction] PRIMARY KEY CLUSTERED (
                    [TransactionID] ASC,
                    [DocumentDate] ASC
                ) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) 
                ON [TremolQuarterlyPartitionScheme]([DocumentDate])
            );

            -- Create indexes
            CREATE NONCLUSTERED INDEX [IX_tremolETRTransaction_ERPDocument] ON [dbo].[_tremolETRTransaction]
            (
                [ERPDocumentID] ASC
            )
            INCLUDE ([Status], [QRCodePath], [CUIN], [DeviceSerial]) 
            WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON)
            ON [TremolQuarterlyPartitionScheme]([DocumentDate]);

            CREATE NONCLUSTERED INDEX [IX_tremolETRTransaction_DocumentNumber] ON [dbo].[_tremolETRTransaction]
            (
                [DocumentNumber] ASC
            )
            INCLUDE ([Status], [QRCodePath], [CUIN], [DeviceSerial]) 
            WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON)
            ON [TremolQuarterlyPartitionScheme]([DocumentDate]);

            CREATE NONCLUSTERED INDEX [IX_tremolETRTransaction_Status] ON [dbo].[_tremolETRTransaction]
            (
                [Status] ASC,
                [DocumentDate] ASC
            )
            INCLUDE ([DocumentNumber], [DeviceSerial], [ERPDocumentID]) 
            WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON)
            ON [TremolQuarterlyPartitionScheme]([DocumentDate]);
            ";

            await ExecuteNonQuery(connection, sql);
        }

        private async Task CreateTremolArchiveTable(SqlConnection connection)
        {
            string sql = @"
            CREATE TABLE [dbo].[_tremolETRTransaction_Archive](
                [ArchiveID] [int] IDENTITY(1,1) NOT NULL,
                [TransactionID] [int] NOT NULL,
                [DocumentDate] [date] NOT NULL,
                [DocumentTime] [time](7) NULL,
                [ERPDocumentID] [int] NULL,
                [DocumentNumber] [varchar](50) NULL,
                [DocumentType] [varchar](10) NULL,
                [CustomerName] [varchar](150) NULL,
                [CustomerPIN] [varchar](50) NULL,
                [CustomerHSCode] [varchar](50) NULL,
                [LocationCode] [varchar](100) NULL,
                [TotalExclusive] [decimal](18,2) NULL,
                [TotalTax] [decimal](18,2) NULL,
                [TotalInclusive] [decimal](18,2) NULL,
                [Status] [varchar](20) NULL,
                [ProcessingAttempts] [int] NULL,
                [ErrorMessage] [varchar](500) NULL,
                [DeviceSerial] [varchar](50) NULL,
                [CUIN] [varchar](50) NULL,
                [QRCodePath] [varchar](255) NULL,
                [BaseInvoiceID] [int] NULL,
                [BaseInvoiceNumber] [varchar](50) NULL,
                [BaseCUIN] [varchar](50) NULL,
                [ArchivedAt] [datetime] NOT NULL DEFAULT (getdate()),
                CONSTRAINT [PK_tremolETRTransaction_Archive] PRIMARY KEY CLUSTERED (
                    [ArchiveID] ASC,
                    [DocumentDate] ASC
                ) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) 
                ON [TremolQuarterlyPartitionScheme]([DocumentDate])
            );

            CREATE NONCLUSTERED INDEX [IX_tremolETRTransaction_Archive_Date] ON [dbo].[_tremolETRTransaction_Archive]
            (
                [DocumentDate] ASC,
                [Status] ASC
            )
            INCLUDE ([TransactionID], [DocumentNumber], [DeviceSerial]) 
            WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON)
            ON [TremolQuarterlyPartitionScheme]([DocumentDate]);
            ";

            await ExecuteNonQuery(connection, sql);
        }

        private async Task CreateTremolHistoryTable(SqlConnection connection)
        {
            string sql = @"
            CREATE TABLE [dbo].[_tremolETRTransaction_History](
                [HistoryID] [int] IDENTITY(1,1) NOT NULL,
                [TransactionID] [int] NOT NULL,
                [Status] [varchar](20) NULL,
                [ErrorMessage] [varchar](500) NULL,
                [ChangedAt] [datetime] NULL DEFAULT (getdate()),
                [ChangedBy] [varchar](50) NULL,
                PRIMARY KEY CLUSTERED (
                    [HistoryID] ASC
                ) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON)
            );

            CREATE NONCLUSTERED INDEX [IX_tremolETRTransaction_History_TransID] ON [dbo].[_tremolETRTransaction_History]
            (
                [TransactionID] ASC
            )
            INCLUDE ([Status], [ChangedAt]) 
            WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
            ";

            await ExecuteNonQuery(connection, sql);
        }

        private async Task CreateInvNumTrigger(SqlConnection connection)
        {
            string sql = @"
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
    ";

            await ExecuteNonQuery(connection, sql);
        }

        private async Task CreateHistoryTrigger(SqlConnection connection)
        {
            string sql = @"
            CREATE TRIGGER [dbo].[TR_tremolETRTransaction_History]
            ON [dbo].[_tremolETRTransaction]
            AFTER UPDATE
            AS
            BEGIN
                SET NOCOUNT ON;

                INSERT INTO dbo._tremolETRTransaction_History (
                    TransactionID,
                    Status,
                    ErrorMessage,
                    ChangedAt,
                    ChangedBy
                )
                SELECT 
                    i.TransactionID,
                    i.Status,
                    i.ErrorMessage,
                    GETDATE(),
                    SYSTEM_USER
                FROM inserted i
                JOIN deleted d ON i.TransactionID = d.TransactionID
                WHERE i.Status <> d.Status OR 
                      ISNULL(i.ErrorMessage,'') <> ISNULL(d.ErrorMessage,'');
            END;
            ";

            await ExecuteNonQuery(connection, sql);
        }

        private string GetStoredProcedureDefinition(string procedureName)
        {
            switch (procedureName)
            {
                case "Tremol_GetPendingFiscalization":
                    return @"
                    CREATE PROCEDURE [dbo].[Tremol_GetPendingFiscalization]  
                        @MinimumFiscalizeDate datetime='2025-01-01',
                         @BatchSize int = 50,
						 @MaxRetries int = 3
                    AS
                    BEGIN
                        SET NOCOUNT ON;
                    
                        -- Get pending documents directly from our transaction table
                        SELECT TOP (@BatchSize)
                            t.ERPDocumentID as Id,
                            t.DocumentNumber as InvoiceNumber,
                            CASE WHEN t.DocumentType = 'INVOICE' THEN 4 WHEN t.DocumentType = 'POSINVOICE' THEN 6 ELSE 1 END as DocType,
                            t.ProcessingAttempts,
                            t.DocumentDate as InvoiceDate,
                            1 as TaxInclusive, -- Assuming all are tax inclusive
                            t.TotalExclusive as TotalExcl,
                            t.TotalTax as TotalTax,
                            t.TotalInclusive as TotalIncl,
                            t.LocationCode as Location,
                            t.CustomerPIN as CustomerPIN,
                            t.CustomerHSCode as CustomerHSCode,
                            t.CustomerName as CustomerName,
                            t.BaseInvoiceID as iLinkedDocID,
                            t.BaseInvoiceNumber as DeliveryNote,
                            t.BaseCUIN as BaseCUIN,
                            t.TransactionID as ETRTransactionId,
                            NULL as LinkedInvoiceDevice -- To be determined during processing
                        FROM _tremolETRTransaction t
                        WHERE t.Status = 'PENDING' OR  t.Status = 'SKIPPED'
                        AND t.DocumentDate >= @MinimumFiscalizeDate
                        AND DATEDIFF(DAY, t.DocumentDate, GETDATE()) <= 30 -- Only process last 30 days
						AND (t.ProcessingAttempts < @MaxRetries OR t.ProcessingAttempts IS NULL)
						ORDER BY t.DocumentDate, t.ProcessingAttempts; -- Process oldest first, prioritize fewer retries
                    END;";

                case "Tremol_ValidateCreditNote":
                    return @"
                    CREATE PROCEDURE [dbo].[Tremol_ValidateCreditNote]  
                        @CreditNoteId int
                    AS
                    BEGIN
                        SET NOCOUNT ON;
                        
                        -- Check if this is a credit note
                        DECLARE @DocType int;
                        DECLARE @IsValid bit = 0;
                        DECLARE @ValidationMessage varchar(255) = NULL;
                        DECLARE @BaseDeviceNo varchar(50) = NULL;
                    
                        -- First check in our transaction table
                        IF EXISTS (SELECT 1 FROM _tremolETRTransaction WHERE ERPDocumentID = @CreditNoteId AND DocumentType = 'CREDITNOTE')
                        BEGIN
                            SET @DocType = 1; -- It's a credit note
                        END
                        ELSE
                        BEGIN
                            -- Fallback to InvNum check
                            SELECT @DocType = DocType FROM InvNum WHERE AutoIndex = @CreditNoteId;
                        END
                        
                        IF @DocType <> 1
                        BEGIN
                            SELECT 0 as IsValid, 'Document is not a credit note' as ValidationMessage, NULL as BaseInvoiceDevice;
                            RETURN;
                        END
                        
                        -- Get credit note details
                        DECLARE 
                            @LinkedDocID int,
                            @BaseInvoiceNumber varchar(50),
                            @BaseCUIN varchar(50);
                            
                        -- Try to get from our transaction table first
                        SELECT 
                            @LinkedDocID = BaseInvoiceID,
                            @BaseInvoiceNumber = BaseInvoiceNumber,
                            @BaseCUIN = BaseCUIN
                        FROM _tremolETRTransaction
                        WHERE ERPDocumentID = @CreditNoteId AND DocumentType = 'CREDITNOTE';
                        
                        -- If not found, get from InvNum
                        IF @LinkedDocID IS NULL AND @BaseInvoiceNumber IS NULL
                        BEGIN
                            SELECT 
                                @LinkedDocID = iLinkedDocID,
                                @BaseInvoiceNumber = DeliveryNote,
                                @BaseCUIN = ucIDCrnTaxInvoiceNo
                            FROM InvNum
                            WHERE AutoIndex = @CreditNoteId;
                        END
                        
                        -- Process based on credit note type
                        IF @LinkedDocID IS NOT NULL AND @LinkedDocID > 0
                        BEGIN
                            -- This is a linked credit note
                            -- Check if the base invoice exists and has been fiscalized
                            DECLARE 
                                @BaseInvoiceExists bit = 0,
                                @BaseFiscalized bit = 0,
                                @BaseDeviceCode varchar(50),
                                @BaseInvoiceDate datetime;
                                
                            -- Check in our transaction table first
                            SELECT 
                                @BaseInvoiceExists = 1,
                                @BaseInvoiceDate = DocumentDate
                            FROM _tremolETRTransaction
                            WHERE ERPDocumentID = @LinkedDocID
                            AND (DocumentType = 'INVOICE' OR DocumentType = 'POSINVOICE');
                                
                            IF @BaseInvoiceExists = 0
                            BEGIN
                                -- Check in InvNum
                                SELECT 
                                    @BaseInvoiceExists = 1,
                                    @BaseInvoiceDate = InvDate
                                FROM InvNum
                                WHERE AutoIndex = @LinkedDocID
                                AND DocType IN (4, 6); -- Must be an invoice
                            END
                                
                            IF @BaseInvoiceExists = 0
                            BEGIN
                                SELECT 0 as IsValid, 'Base invoice does not exist' as ValidationMessage, NULL as BaseInvoiceDevice;
                                RETURN;
                            END
                                
                            -- Check if base invoice is fiscalized
                            SELECT 
                                @BaseFiscalized = 1,
                                @BaseDeviceCode = DeviceSerial
                            FROM _tremolETRTransaction
                            WHERE ERPDocumentID = @LinkedDocID
                            AND Status = 'COMPLETED';
                            
                            -- If not found in transaction table, check the InvNum table
                            IF @BaseFiscalized = 0
                            BEGIN
                                SELECT 
                                    @BaseFiscalized = CASE WHEN ucIDSOrdTaxFileNo IS NOT NULL AND ucIDSOrdTaxReceiptNo IS NOT NULL THEN 1 ELSE 0 END,
                                    @BaseDeviceCode = ulIDSOrdOrdLocation
                                FROM InvNum
                                WHERE AutoIndex = @LinkedDocID
                                AND ucIDSOrdTaxFileNo IS NOT NULL AND ucIDSOrdTaxReceiptNo IS NOT NULL;
                            END
                                
                            IF @BaseFiscalized = 0
                            BEGIN
                                SELECT 0 as IsValid, 'Base invoice has not been fiscalized yet' as ValidationMessage, NULL as BaseInvoiceDevice;
                                RETURN;
                            END
                                
                           -- Check 6-month window (180 days)
                            IF DATEDIFF(DAY, @BaseInvoiceDate, GETDATE()) > 180
                            BEGIN
                                SELECT 0 as IsValid, 'Credit note exceeds 6-month window from base invoice' as ValidationMessage, @BaseDeviceCode as BaseInvoiceDevice;
                                RETURN;
                            END
                                
                            -- All validations passed for linked credit note
                            SELECT 1 as IsValid, NULL as ValidationMessage, @BaseDeviceCode as BaseInvoiceDevice;
                            RETURN;
                        END
                        ELSE
                        BEGIN
                            -- This is a manual credit note
                            -- Check if base invoice reference is provided
                            IF @BaseInvoiceNumber IS NULL OR @BaseInvoiceNumber = ''
                            BEGIN
                                SELECT 0 as IsValid, 'Manual credit note is missing base invoice number reference' as ValidationMessage, NULL as BaseInvoiceDevice;
                                RETURN;
                            END
                                
                            -- Check if CUIN reference is provided
                            IF @BaseCUIN IS NULL OR @BaseCUIN = ''
                            BEGIN
                                SELECT 0 as IsValid, 'Manual credit note is missing base invoice CUIN reference' as ValidationMessage, NULL as BaseInvoiceDevice;
                                RETURN;
                            END
                                
                            -- All validations passed for manual credit note
                            SELECT 1 as IsValid, NULL as ValidationMessage, NULL as BaseInvoiceDevice;
                            RETURN;
                        END
                    END;";

                case "Tremol_ValidateCreditNoteComplete":
                    return @"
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
                                CASE DocType WHEN 1 THEN 'CREDITNOTE' WHEN 6 THEN 'POSINVOICE' ELSE 'INVOICE' END,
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
                                    @BaseStatus = CASE WHEN ucIDSOrdTaxFileNo IS NOT NULL AND ucIDSOrdTaxReceiptNo IS NOT NULL THEN 'COMPLETED' ELSE NULL END,
                                    @BaseDeviceCode = ulIDSOrdOrdLocation,
                                    @BaseInvoiceDate = InvDate
                                FROM InvNum
                                WHERE AutoIndex = @BaseInvoiceID
                                AND ucIDSOrdTaxFileNo IS NOT NULL AND ucIDSOrdTaxReceiptNo IS NOT NULL;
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
                    END;";

                case "Tremol_ValidateAndGetBaseInvoice":
                    return @"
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
                            @BaseInvoiceDate = DocumentDate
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
                    END;";

                case "Tremol_UpdateFiscalizationResult":
                    return @"
                    CREATE PROCEDURE [dbo].[Tremol_UpdateFiscalizationResult]
                        @DocumentId int,
                        @CUIN varchar(50),
                        @QRCodePath varchar(255),
                        @DeviceSerial varchar(50),
                        @FiscalDateTime datetime,
                        @ExclAmt decimal(18,2),
                        @VATAmt decimal(18,2),
                        @InclAmt decimal(18,2),
                        @TryNo int = 1,
                        @Remarks varchar(255) = NULL
                    AS
                    BEGIN
                        SET NOCOUNT ON;
                        BEGIN TRANSACTION;
                        
                        BEGIN TRY
                            -- Verify document exists in our transaction table
                            IF NOT EXISTS (SELECT 1 FROM _tremolETRTransaction WHERE ERPDocumentID = @DocumentId)
                            BEGIN
                                RAISERROR('Document ID does not exist in transaction table', 16, 1);
                                ROLLBACK TRANSACTION;
                                RETURN;
                            END
                            
                            -- Get document type
                            DECLARE @DocType varchar(10);
                            SELECT @DocType = DocumentType FROM _tremolETRTransaction WHERE ERPDocumentID = @DocumentId;
                            
                            -- Update transaction table
                            UPDATE _tremolETRTransaction
                            SET 
                                CUIN = @CUIN,
                                QRCodePath = @QRCodePath,
                                DeviceSerial = @DeviceSerial,
                                FiscalizedAt = @FiscalDateTime,
                                TotalExclusive = @ExclAmt,
                                TotalTax = @VATAmt,
                                TotalInclusive = @InclAmt,
                                Status = 'COMPLETED',
                                ProcessingAttempts = @TryNo,
                                ErrorMessage = @Remarks,
                                UpdatedAt = GETDATE()
                            WHERE ERPDocumentID = @DocumentId;
                            
                            -- Update InvNum table based on document type
                            IF @DocType = 'CREDITNOTE'
                            BEGIN
                                UPDATE InvNum
                                SET 
                                    ucIDCrnTaxFileNo = @QRCodePath,      -- QR code path
                                    ucIDCrnTaxReceiptNo = @CUIN         -- CUIN/Receipt number           
                                WHERE AutoIndex = @DocumentId;
                            END
                            ELSE -- INVOICE
                            BEGIN
                                UPDATE InvNum
                                SET 
                                    ucIDSOrdTaxFileNo = @QRCodePath,      -- QR code path
                                    ucIDSOrdTaxReceiptNo = @CUIN         -- CUIN/Receipt number         
                                WHERE AutoIndex = @DocumentId;
                            END
                            
                            COMMIT TRANSACTION;
                            RETURN 0; -- Success
                        END TRY
                        BEGIN CATCH
                            ROLLBACK TRANSACTION;
                            
                            -- Log error details
                            DECLARE @ErrorMessage NVARCHAR(4000) = ERROR_MESSAGE();
                            DECLARE @ErrorSeverity INT = ERROR_SEVERITY();
                            DECLARE @ErrorState INT = ERROR_STATE();
                
                            RAISERROR (@ErrorMessage, @ErrorSeverity, @ErrorState);
                            RETURN -1; -- Failure
                        END CATCH;
                    END;";

                case "Tremol_GetDocumentLines":
                    return @"
                    CREATE PROCEDURE [dbo].[Tremol_GetDocumentLines]
                        @DocumentId int
                    AS
                    BEGIN
                        SET NOCOUNT ON;
                    
                        -- Validate that the document exists
                        IF NOT EXISTS (SELECT 1 FROM InvNum WHERE AutoIndex = @DocumentId)
                        BEGIN
                            RAISERROR('Document ID does not exist', 16, 1);
                            RETURN;
                        END
                    
                        SELECT 
                            l.idInvoiceLines as LineId,
                           
                            l.fQuantity as Quantity,
                            l.fUnitPriceExcl as UnitPrice,
                            l.fTaxRate as VATRate,
                            l.fLineDiscount as DiscountPercentage,
                            s.ucIITaxHSCode as HSCode,
                            s.Code as ItemCode,
                            s.Description_1 as ItemName,
                            l.fQuantityLineTotExcl as LineTotalExcl,
                            l.fQuantityLineTotIncl as LineTotalIncl,
                            l.fQuantityLineTaxAmount as LineTaxAmount,
                            l.fUnitCost as UnitCost
                        FROM _btblInvoiceLines l
                        LEFT JOIN StkItem s ON l.iStockCodeID = s.StockLink
                        WHERE l.iInvoiceID = @DocumentId
                        ORDER BY l.idInvoiceLines;
                        
                        -- Check for missing HS codes and log warning
                        DECLARE @MissingHSCodes int;
                        
                        SELECT @MissingHSCodes = COUNT(*)
                        FROM _btblInvoiceLines l
                        LEFT JOIN StkItem s ON l.iStockCodeID = s.StockLink
                        WHERE l.iInvoiceID = @DocumentId
                        AND (s.ucIITaxHSCode IS NULL OR s.ucIITaxHSCode = '');
                        
                        IF @MissingHSCodes > 0
                        BEGIN
                            DECLARE @WarningMsg varchar(100);
                            SET @WarningMsg = 'WARNING: Document ' + CAST(@DocumentId as varchar) + ' has ' + CAST(@MissingHSCodes as varchar) + ' item(s) with missing HS codes';
                            PRINT @WarningMsg;
                        END
                    END;";

                case "Tremol_CheckDocumentHSCodes":
                    return @"
                    CREATE PROCEDURE [dbo].[Tremol_CheckDocumentHSCodes]
                        @DocumentId int
                    AS
                    BEGIN
                        SET NOCOUNT ON;
                    
                        -- Validate document exists
                        IF NOT EXISTS (SELECT 1 FROM InvNum WHERE AutoIndex = @DocumentId)
                        BEGIN
                            RAISERROR('Document ID does not exist', 16, 1);
                            RETURN -1;
                        END
                    
                        -- Check for missing HS codes
                        SELECT 
                            COUNT(CASE WHEN s.ucIITaxHSCode IS NULL OR s.ucIITaxHSCode = '' THEN 1 END) as MissingHSCodes,
                            COUNT(*) as TotalLines,
                            CASE 
                                WHEN COUNT(*) = 0 THEN 'No line items found'
                                WHEN COUNT(CASE WHEN s.ucIITaxHSCode IS NULL OR s.ucIITaxHSCode = '' THEN 1 END) = 0 THEN 'All HS codes present'
                                ELSE CAST(COUNT(CASE WHEN s.ucIITaxHSCode IS NULL OR s.ucIITaxHSCode = '' THEN 1 END) as varchar) + ' of ' + 
                                     CAST(COUNT(*) as varchar) + ' items missing HS codes'
                            END as ValidationMessage
                        FROM _btblInvoiceLines l
                        LEFT JOIN StkItem s ON l.iStockCodeID = s.StockLink
                        WHERE l.iInvoiceID = @DocumentId;
                        
                        RETURN 0; -- Success
                    END;";

                case "Tremol_UpdateTransactionStatus":
                    return @"
                    CREATE PROCEDURE [dbo].[Tremol_UpdateTransactionStatus]
                        @TransactionId int,
                        @Status varchar(20),
                        @Remarks varchar(500) = NULL
                    AS
                    BEGIN
                        SET NOCOUNT ON;
                        
                        -- Validate status value
                        IF @Status NOT IN ('PENDING', 'PROCESSING', 'COMPLETED', 'FAILED','SKIPPED')
                        BEGIN
                            RAISERROR('Invalid status value. Allowed values: PENDING, PROCESSING, COMPLETED, FAILED,SKIPPED', 16, 1);
                            RETURN -1;
                        END
                        
                        -- First check in our transaction table
                        IF EXISTS (SELECT 1 FROM _tremolETRTransaction WHERE TransactionID = @TransactionId)
                        BEGIN
                            -- Update transaction status
                            UPDATE _tremolETRTransaction
                            SET 
                                Status = @Status,
                                ErrorMessage = @Remarks,
                                UpdatedAt = GETDATE(),
                                ProcessingAttempts = CASE WHEN @Status IN ('SKIPPED', 'FAILED') THEN ProcessingAttempts + 1 ELSE ProcessingAttempts END
                            WHERE TransactionID = @TransactionId;
                            
                            RETURN 0; -- Success
                        END
                        
                        -- If not found by TransactionID, try by DocumentID (backward compatibility)
                        IF EXISTS (SELECT 1 FROM _tremolETRTransaction WHERE ERPDocumentID = @TransactionId)
                        BEGIN
                            -- Update transaction status
                            UPDATE _tremolETRTransaction
                            SET 
                                Status = @Status,
                                ErrorMessage = @Remarks,
                                UpdatedAt = GETDATE(),
                                ProcessingAttempts = CASE WHEN @Status IN ('SKIPPED', 'FAILED') THEN ProcessingAttempts + 1 ELSE ProcessingAttempts END
                            WHERE ERPDocumentID = @TransactionId;
                            
                            RETURN 0; -- Success
                        END
                        
                        RAISERROR('Transaction ID not found', 16, 1);
                        RETURN -1;
                    END;";

                case "Tremol_CheckSystemHealth":
                    return @"
                    CREATE PROCEDURE [dbo].[Tremol_CheckSystemHealth]
                    AS
                    BEGIN
                        SET NOCOUNT ON;
                        
                        -- Check database configuration
                        SELECT 
                            DB_NAME() as DatabaseName, 
                            CASE 
                                WHEN EXISTS (SELECT 1 FROM sys.change_tracking_databases WHERE database_id = DB_ID()) 
                                THEN 'Enabled' 
                                ELSE 'Disabled' 
                            END as ChangeTrackingStatus,
                            CHANGE_TRACKING_MIN_VALID_VERSION(OBJECT_ID('InvNum')) as MinValidVersion,
                            CHANGE_TRACKING_CURRENT_VERSION() as CurrentVersion;
                        
                        -- Check partition health
                        SELECT 
                            p.partition_number as PartitionNumber,
                            CONVERT(DATE, r.value) as PartitionBoundary,
                            p.[rows] as [RowCount]
                        FROM sys.partitions p
                        JOIN sys.tables t ON p.object_id = t.object_id
                        JOIN sys.indexes i ON p.object_id = i.object_id AND p.index_id = i.index_id
                        JOIN sys.partition_schemes ps ON i.data_space_id = ps.data_space_id
                        JOIN sys.partition_functions pf ON ps.function_id = pf.function_id
                        LEFT JOIN sys.partition_range_values r ON pf.function_id = r.function_id 
                            AND r.boundary_id = p.partition_number - 1
                        WHERE t.name = '_tremolETRTransaction'
                        AND i.index_id = 1
                        ORDER BY p.partition_number;
                        
                        -- Check transaction status distribution
                        SELECT 
                            Status,
                            COUNT(*) as [Count],
                            MIN(DocumentDate) as OldestTransaction,
                            MAX(DocumentDate) as NewestTransaction
                        FROM _tremolETRTransaction
                        GROUP BY Status;
                        
                        -- Check for pending transactions older than 24 hours
                        SELECT 
                            COUNT(*) as AgedPendingCount
                        FROM _tremolETRTransaction
                        WHERE Status = 'PENDING'
                        AND DATEDIFF(HOUR, CreatedAt, GETDATE()) > 24;
                        
                        RETURN 0; -- Success
                    END;";

                case "Tremol_ArchiveTransactions":
                    return @"
                    CREATE PROCEDURE [dbo].[Tremol_ArchiveTransactions]
                        @MonthsToKeep int = 6
                    AS
                    BEGIN
                        SET NOCOUNT ON;
                        BEGIN TRANSACTION;
                        
                        BEGIN TRY
                            DECLARE @CutoffDate date = DATEADD(MONTH, -@MonthsToKeep, GETDATE());
                            DECLARE @ArchiveCount int = 0;
                            
                            -- Archive old transactions
                            INSERT INTO _tremolETRTransaction_Archive (
                                TransactionID,
                                DocumentDate,
                                DocumentTime,
                                ERPDocumentID,
                                DocumentNumber,
                                DocumentType,
                                CustomerName,
                                CustomerPIN,
                                CustomerHSCode,
                                LocationCode,
                                TotalExclusive,
                                TotalTax,
                                TotalInclusive,
                                Status,
                                ProcessingAttempts,
                                ErrorMessage,
                                DeviceSerial,
                                CUIN,
                                QRCodePath,
                                BaseInvoiceID,
                                BaseInvoiceNumber,
                                BaseCUIN,
                                ArchivedAt
                            )
                            SELECT 
                                TransactionID,
                                DocumentDate,
                                DocumentTime,
                                ERPDocumentID,
                                DocumentNumber,
                                DocumentType,
                                CustomerName,
                                CustomerPIN,
                                CustomerHSCode,
                                LocationCode,
                                TotalExclusive,
                                TotalTax,
                                TotalInclusive,
                                Status,
                                ProcessingAttempts,
                                ErrorMessage,
                                DeviceSerial,
                                CUIN,
                                QRCodePath,
                                BaseInvoiceID,
                                BaseInvoiceNumber,
                                BaseCUIN,
                                GETDATE()
                            FROM _tremolETRTransaction
                            WHERE DocumentDate < @CutoffDate
                            AND Status IN ('COMPLETED', 'FAILED');
                            
                            SET @ArchiveCount = @@ROWCOUNT;
                            
                            -- Delete archived records
                            DELETE FROM _tremolETRTransaction
                            WHERE DocumentDate < @CutoffDate
                            AND Status IN ('COMPLETED', 'FAILED')
                            AND EXISTS (
                                SELECT 1 
                                FROM _tremolETRTransaction_Archive a 
                                WHERE a.TransactionID = _tremolETRTransaction.TransactionID
                            );
                            
                            COMMIT TRANSACTION;
                            
                            SELECT @ArchiveCount AS ArchivedRecords;
                            RETURN 0; -- Success
                        END TRY
                        BEGIN CATCH
                            ROLLBACK TRANSACTION;
                            
                            -- Log error details
                            DECLARE @ErrorMessage NVARCHAR(4000) = ERROR_MESSAGE();
                            DECLARE @ErrorSeverity INT = ERROR_SEVERITY();
                            DECLARE @ErrorState INT = ERROR_STATE();
                
                            RAISERROR (@ErrorMessage, @ErrorSeverity, @ErrorState);
                            RETURN -1; -- Failure
                        END CATCH;
                    END;";

                case "Tremol_ResetTransaction":
                    return @"
                    CREATE PROCEDURE [dbo].[Tremol_ResetTransaction]
                        @TransactionId int
                    AS
                    BEGIN
                        SET NOCOUNT ON;
                        
                        -- First try by TransactionID
                        IF EXISTS (SELECT 1 FROM _tremolETRTransaction WHERE TransactionID = @TransactionId)
                        BEGIN
                            UPDATE _tremolETRTransaction
                            SET 
                                Status = 'PENDING',
                                ErrorMessage = 'Manually reset at ' + CONVERT(varchar, GETDATE(), 120),
                                UpdatedAt = GETDATE()
                            WHERE TransactionID = @TransactionId
                            AND Status IN ('SKIPPED','PROCESSING', 'FAILED');
                            
                            IF @@ROWCOUNT > 0
                            BEGIN
                                SELECT 'Transaction reset successfully' as Result;
                                RETURN 0;
                            END
                        END
                        
                        -- If not found or not reset by TransactionID, try by DocumentID
                        IF EXISTS (SELECT 1 FROM _tremolETRTransaction WHERE ERPDocumentID = @TransactionId)
                        BEGIN
                            UPDATE _tremolETRTransaction
                            SET 
                                Status = 'PENDING',
                                ErrorMessage = 'Manually reset at ' + CONVERT(varchar, GETDATE(), 120),
                                UpdatedAt = GETDATE()
                            WHERE ERPDocumentID = @TransactionId
                            AND Status IN ('SKIPPED','PROCESSING', 'FAILED');
                            
                            IF @@ROWCOUNT > 0
                            BEGIN
                                SELECT 'Transaction reset successfully' as Result;
                                RETURN 0;
                            END
                        END
                        
                        RAISERROR('Transaction ID not found or not in a state that can be reset', 16, 1);
                        RETURN -1;
                    END;";

                case "Tremol_GetTransactionStats":
                    return @"
                    CREATE PROCEDURE [dbo].[Tremol_GetTransactionStats]
                        @Days int = 7
                    AS
                    BEGIN
                        SET NOCOUNT ON;
                        
                        -- Daily transaction counts by type and status
                        SELECT 
                            CONVERT(date, DocumentDate) as TransactionDate,
                            DocumentType,
                            Status,
                            COUNT(*) as TransactionCount,
                            SUM(TotalExclusive) as TotalExcl,
                            SUM(TotalTax) as TotalVAT,
                            SUM(TotalInclusive) as TotalIncl,
                            COUNT(DISTINCT DeviceSerial) as DeviceCount
                        FROM _tremolETRTransaction
                        WHERE DocumentDate >= DATEADD(DAY, -@Days, GETDATE())
                        GROUP BY 
                            CONVERT(date, DocumentDate),
                            DocumentType,
                            Status
                        ORDER BY 
                            TransactionDate DESC,
                            DocumentType,
                            Status;
                        
                        -- Device statistics
                        SELECT 
                            DeviceSerial,
                            COUNT(*) as TransactionCount,
                            COUNT(CASE WHEN Status = 'COMPLETED' THEN 1 END) as SuccessCount,
                            COUNT(CASE WHEN Status = 'FAILED' THEN 1 END) as FailedCount,
                            CONVERT(decimal(5,2), 
                                CASE WHEN COUNT(*) = 0 THEN 0 
                                ELSE COUNT(CASE WHEN Status = 'COMPLETED' THEN 1 END) * 100.0 / COUNT(*) 
                                END) as SuccessRate,
                            MIN(DocumentDate) as FirstTransaction,
                            MAX(DocumentDate) as LastTransaction
                        FROM _tremolETRTransaction
                        WHERE DocumentDate >= DATEADD(DAY, -@Days, GETDATE())
                        AND DeviceSerial IS NOT NULL
                        GROUP BY DeviceSerial
                        ORDER BY TransactionCount DESC;
                        
                        -- Current queue status
                        SELECT 
                            Status,
                            COUNT(*) as [Count],
                            MIN(UpdatedAt) as OldestUpdate,
                            MAX(UpdatedAt) as LatestUpdate,
                            AVG(ProcessingAttempts) as AvgRetries
                        FROM _tremolETRTransaction
                        WHERE Status IN ('PENDING', 'PROCESSING', 'FAILED','SKIPPED')
                        GROUP BY Status;
                        
                        RETURN 0; -- Success
                    END;";

                case "Tremol_AddNewPartition":
                    return @"
                    CREATE PROCEDURE [dbo].[Tremol_AddNewPartition]
                    AS
                    BEGIN
                        SET NOCOUNT ON;
                        
                        DECLARE @LastBoundary datetime;
                        
                        -- Get the last boundary point from the partition function WITH EXPLICIT CONVERSION
                        SELECT @LastBoundary = CONVERT(datetime, MAX(p.value))
                        FROM sys.partition_functions AS f
                        JOIN sys.partition_range_values AS p ON f.function_id = p.function_id
                        WHERE f.name = 'TremolQuarterlyPartitionFunction';
                        
                        -- Add a new partition boundary for the next quarter
                        DECLARE @NextQuarterBoundary datetime = DATEADD(QUARTER, 1, @LastBoundary);
                        
                        ALTER PARTITION SCHEME TremolQuarterlyPartitionScheme
                        NEXT USED [PRIMARY];
                        
                        ALTER PARTITION FUNCTION TremolQuarterlyPartitionFunction()
                        SPLIT RANGE(@NextQuarterBoundary);
                        
                        SELECT 
                            'Added new partition boundary for quarter starting: ' + 
                            CONVERT(varchar, @NextQuarterBoundary, 23) AS Result;
                            
                        RETURN 0; -- Success
                    END;";

                default:
                    _logger.LogWarning($"No definition found for stored procedure: {procedureName}");
                    return string.Empty;
            }
        }
    }
}