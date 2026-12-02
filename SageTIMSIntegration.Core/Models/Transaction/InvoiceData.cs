using System;
using System.Collections.Generic;

namespace SageTIMSIntegration.Core.Models.Transaction
{
    /// <summary>
    /// Represents invoice or credit note data for fiscalization process
    /// </summary>
    public class InvoiceData
    {
        // Primary identifiers
        public int Id { get; set; }
        public string InvoiceNumber { get; set; }
        public int DocType { get; set; }  // 1=CreditNote, 4/6=Invoice
        public DateTime InvoiceDate { get; set; }

        // Customer information
        public string CustomerName { get; set; }
        public string CustomerPIN { get; set; }
        public string HeadQuarters { get; set; }
        public string Address { get; set; }
        public string PostalCodeAndCity { get; set; }

        // Totals
        public decimal TotalExcl { get; set; }
        public decimal TotalTax { get; set; }
        public decimal TotalIncl { get; set; }
        public decimal TotalAmount { get; set; }  // For backwards compatibility
        public decimal VATAmount { get; set; }
        public bool TaxInclusive { get; set; } = true;

        // Location and device information
        public string Location { get; set; }
        public string DeviceId { get; set; }

        // Credit note specific information
        public int? iLinkedDocID { get; set; }
        public string DeliveryNote { get; set; }  // BaseInvoiceNumber
        public string BaseCUIN { get; set; }

        // Fiscalization results
        public string CUIN { get; set; }
        public int? ETRTransactionId { get; set; }

        // Other information
        public string ExemptionNum { get; set; }
        public string TraderSystemInvNum { get; set; }
        public List<InvoiceLine> Lines { get; set; } = new List<InvoiceLine>();
        public int ProcessingAttempts { get; set; }
        public string? CustomerHSCode { get; set; }
    }
}

namespace SageTIMSIntegration.Core.Models.Transaction
{
    /// <summary>
    /// Represents a line item within an invoice or credit note
    /// </summary>
    public class InvoiceLine
    {
        // Primary identifiers
        public long LineId { get; set; }
        public string ItemCode { get; set; }
        public string ItemName { get; set; }
        public string Description { get; set; }

        // Quantities and pricing
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal UnitCost { get; set; }
        public decimal DiscountPercentage { get; set; }

        // Tax information
        public decimal VATRate { get; set; }
        public string HSCode { get; set; }

        // Calculated amounts
        public decimal LineAmount { get; set; }
        public decimal LineTotalExcl { get; set; }
        public decimal LineTaxAmount { get; set; }
        public decimal LineTotalIncl { get; set; }

        // Additional information
        public string MeasureUnit { get; set; }
    }
}


namespace SageTIMSIntegration.Core.Models.Transaction
{
    /// <summary>
    /// Represents the result of a fiscal device operation
    /// </summary>
    public class FiscalResult
    {
        // Success status
        public bool Success { get; set; }

        // Fiscal identifiers
        public string CUIN { get; set; }
        public string QRCodePath { get; set; }
        public string QRCodeData { get; set; }

        // Device information
        public string DeviceSerial { get; set; }
        public string Location { get; set; }

        // Timestamps
        public DateTime FiscalDateTime { get; set; }

        // Document information
        public int DocumentId { get; set; }
        public string DocumentType { get; set; }

        // Amounts
        public decimal TotalAmount { get; set; }
        public decimal VATAmount { get; set; }

        // Error information
        public string ErrorCode { get; set; }
        public string ErrorMessage { get; set; }
    }
}