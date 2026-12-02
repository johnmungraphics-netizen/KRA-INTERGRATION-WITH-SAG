using System;
using System.Threading.Tasks;
using SageTIMSIntegration.Core.Models.Transaction;
using SageTIMSIntegration.Core.Models.ErrorHandling;

namespace SageTIMSIntegration.Core.Interfaces
{
    public interface ITransactionProcessor
    {
        /// <summary>
        /// Processes a transaction (invoice or credit note)
        /// </summary>
        Task<FiscalResult> ProcessTransaction(int docEntry, int docType);

        /// <summary>
        /// Validates a transaction before processing
        /// </summary>
        Task ValidateTransaction(QueuedTransaction transaction);

        /// <summary>
        /// Generates QR code for a completed transaction
        /// </summary>
        Task<string> GenerateQRCode(string qrData);

        /// <summary>
        /// Updates the SAGE document with fiscalization results
        /// </summary>
        Task UpdateSageDocument(int documentId, FiscalResult result, string qrCodePath);

        /// <summary>
        /// Gets the processing status for a transaction
        /// </summary>
        Task<TransactionStatus> GetTransactionStatus(int transactionId);

        /// <summary>
        /// Retries a failed transaction
        /// </summary>
        Task RetryTransaction(int transactionId);
    }

    

    public enum DocumentType
    {
        Invoice = 13,
        CreditNote = 14
    }

  
}