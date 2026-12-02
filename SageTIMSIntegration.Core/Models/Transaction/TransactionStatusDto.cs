// Core/Models/Transaction/TransactionStatus.cs
namespace SageTIMSIntegration.Core.Models.Transaction
{
    public class TransactionStatusDto
    {
        public static TransactionStatus Pending;

        public string TransactionId { get; set; }
        public string InvoiceNumber { get; set; }
        public string Status { get; set; }
        public string Device { get; set; }
        public DateTime Timestamp { get; set; }
        public int RetryCount { get; set; }
    }
}