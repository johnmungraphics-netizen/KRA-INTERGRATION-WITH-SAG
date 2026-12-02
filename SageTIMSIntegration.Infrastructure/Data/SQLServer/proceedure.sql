IF EXISTS (SELECT * FROM sys.procedures WHERE name = 'Tremol_GetDocumentLines')
    DROP PROCEDURE [dbo].[Tremol_GetDocumentLines];
GO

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
END;
GO