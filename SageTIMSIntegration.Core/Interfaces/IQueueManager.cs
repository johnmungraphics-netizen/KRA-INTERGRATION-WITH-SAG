using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SageTIMSIntegration.Core.Models.Transaction;

namespace SageTIMSIntegration.Core.Interfaces
{
    public interface IQueueManager
    {
        /// <summary>
        /// Gets the next batch of transactions to process
        /// </summary>
        Task<List<QueuedTransaction>> GetNextBatch(int batchSize);

        /// <summary>
        /// Enqueues a new transaction for processing
        /// </summary>
        Task EnqueueTransaction(InvoiceData invoice, string deviceId);

        /// <summary>
        /// Updates transaction status and details
        /// </summary>
        Task UpdateTransaction(QueuedTransaction transaction);

        /// <summary>
        /// Gets statistics about the queue
        /// </summary>
        Task<QueueStatistics> GetStatistics(DateTime? startDate = null, DateTime? endDate = null);

        /// <summary>
        /// Gets a specific transaction by ID
        /// </summary>
        Task<QueuedTransaction> GetTransaction(int transactionId);

        /// <summary>
        /// Gets filtered transactions based on criteria
        /// </summary>
        Task<PagedResult<QueuedTransaction>> GetFilteredTransactions(
            string status,
            string deviceId,
            DateTime? startDate,
            DateTime? endDate,
            int page,
            int pageSize);

        /// <summary>
        /// Retries failed transactions within a specified timeframe
        /// </summary>
        Task RetryFailedTransactions(DateTime? since = null);

        /// <summary>
        /// Performs queue maintenance (cleanup old records)
        /// </summary>
        Task PerformMaintenance();

        /// <summary>
        /// Validates queue health and raises alerts if needed
        /// </summary>
        Task ValidateQueueHealth();
    }

    public class QueueStatistics
    {
        public Dictionary<TransactionStatus, int> StatusCounts { get; set; }
        public Dictionary<TransactionStatus, double> AverageProcessingTimes { get; set; }
        public int TotalPending { get; set; }
        public int TotalProcessed { get; set; }
        public int TotalFailed { get; set; }
        public double AverageQueueTime { get; set; }
        public Dictionary<string, int> FailuresByDevice { get; set; }
    }

    public class PagedResult<T>
    {
        public List<T> Items { get; set; }
        public int TotalItems { get; set; }
        public int CurrentPage { get; set; }
        public int TotalPages { get; set; }
        public int PageSize { get; set; }
    }
}