CREATE TRIGGER TR_InvNum_FiscalQueue
ON InvNum
AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;

    -- Don't queue excluded customer groups
    IF EXISTS (
        SELECT 1 
        FROM inserted i
        JOIN Client c ON i.AccountID = c.DCLink
        WHERE c.ulARAcType IN ('CPW','CPR','CP','CPC','CPN','CPV','BDFV')
    )
    BEGIN
        RETURN;
    END

    -- Don't queue DontSign documents
    IF EXISTS (
        SELECT 1 
        FROM inserted 
        WHERE ulIDSOrdOrdLocation = 'DONTSIGN'
    )
    BEGIN
        RETURN;
    END

    INSERT INTO _cplETRTransaction (
        Date_Posted,
        Time_Posted,
        Invoice_ID,
        Invoice_Date,
        Doc_Type,
        Status,
        ERPInvoiceNo
    )
    SELECT 
        CAST(GETDATE() AS date),
        CAST(GETDATE() AS time),
        i.InvNumber,
        i.InvDate,
        CASE i.DocType 
            WHEN 0 THEN 'INV'
            WHEN 4 THEN 'CRN'
        END,
        'Pending',
        i.AutoIndex
    FROM inserted i;
END