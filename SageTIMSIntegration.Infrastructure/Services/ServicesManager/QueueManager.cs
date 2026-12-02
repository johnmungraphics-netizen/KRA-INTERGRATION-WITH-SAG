using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Infrastructure.Data.SQLite;
using System.Collections.Generic;
using System.Linq;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Infrastructure.Mappers;
using static SageTIMSIntegration.Infrastructure.Services.ServicesManager.AlertManager;
using SageTIMSIntegration.Core.Models.Alerts;

namespace SageTIMSIntegration.Infrastructure.Services.ServicesManager
{
    public class QueueManager : IQueueManager
    {
        private readonly ILogger<QueueManager> _logger;
        private readonly QueueRepository _queueRepository;
        private readonly IAlertManager _alertManager;
        private readonly SystemSettings _settings;

        public QueueManager(
            ILogger<QueueManager> logger,
            QueueRepository queueRepository,
            IAlertManager alertManager,
            SystemSettings settings)
        {
            _logger = logger;
            _queueRepository = queueRepository;
            _alertManager = alertManager;
            _settings = settings;
        }


        public async Task<List<Core.Models.Transaction.QueuedTransaction>> GetNextBatch(int batchSize)
        {
            try
            {
                // Set the max retry limit to 3 as per your requirement
                int maxRetries = 1;
                var transactions = await _queueRepository.GetPendingTransactions(batchSize, maxRetries);
                var mappedTransactions = transactions.Select(QueueMapper.ToInterface).ToList();

                if (mappedTransactions.Count > 0)
                {
                    _logger.LogInformation(
                        "Retrieved {Count} transactions for processing from SQLite queue (max retry count: {MaxRetries})",
                        mappedTransactions.Count, maxRetries);

                    // Detailed logging for each transaction for debugging purposes
                    foreach (var transaction in mappedTransactions)
                    {
                        _logger.LogDebug(
                            "Retrieved pending transaction - ID: {Id}, DocumentId: {DocumentId}, Status: {Status}, RetryCount: {RetryCount}",
                            transaction.Id,
                            transaction.DocumentId,
                            transaction.Status,
                            transaction.ProcessingAttempt);
                    }
                }

                var stats = await _queueRepository.GetQueueStatistics();
                var mappedStats = QueueMapper.ToInterface(stats);

                if (mappedStats.StatusCounts.GetValueOrDefault(Core.Models.Transaction.TransactionStatus.Pending) > _settings.QueueWarningThreshold)
                {
                    await _alertManager.RaiseAlert(new AlertDefinition
                    {
                        AlertId = "QUEUE_WARNING",
                        Title = "High Queue Count",
                        Severity = AlertSeverity.Warning,
                        Description = $"Queue contains {mappedStats.StatusCounts[Core.Models.Transaction.TransactionStatus.Pending]} pending transactions"
                    }, mappedStats);
                }

                return mappedTransactions;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving transactions from queue");
                throw;
            }
        }


        public async Task<Core.Models.Transaction.QueuedTransaction> GetTransaction(int transactionId)
        {
            try
            {
                var transaction = await _queueRepository.GetTransactionById(transactionId);
                return QueueMapper.ToInterface(transaction);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving transaction {TransactionId}", transactionId);
                throw;
            }
        }

        public async Task EnqueueTransaction(InvoiceData invoice, string deviceId)
        {
            try
            {
                _logger.LogInformation(
                   "QueueManager - Enqueueing transaction - DocumentId: {DocumentId}, InvoiceNumber: '{InvoiceNumber}', DocType: {DocType}, Location: '{Location}', DeviceId: '{DeviceId}'",
                   invoice.Id,
                   invoice.InvoiceNumber ?? "NULL",
                   invoice.DocType == 1 ? "CreditNote" : "Invoice",
                   invoice.Location ?? "NULL",
                   deviceId ?? "NULL");

                var transaction = new Core.Models.Transaction.QueuedTransaction
                {
                    DocumentId = invoice.Id,
                    DocumentType = invoice.DocType == 1 ? Core.Interfaces.DocumentType.CreditNote : Core.Interfaces.DocumentType.Invoice,
                    Location = deviceId,
                    Data = invoice,
                    Status = Core.Models.Transaction.TransactionStatus.Pending
                };


                // Log the transaction object that will be passed to QueueRepository
                _logger.LogInformation(
                    "QueueManager - Prepared transaction object - Id: {Id}, DocumentId: {DocumentId}, DocumentNumber: '{DocumentNumber}', DocumentType: {DocumentType}, Location: '{Location}', Status: {Status}",
                    transaction.Id,
                    transaction.DocumentId,
                    transaction.DocumentNumber ?? "NULL",
                    transaction.DocumentType,
                    transaction.Location ?? "NULL",
                    transaction.Status);


                var repoTransaction = QueueMapper.ToRepository(transaction);


                // Log the mapped repository object
                _logger.LogInformation(
                    "QueueManager - Mapped to repository object - Id: {Id}, DocumentId: {DocumentId}, DocumentNumber: '{DocumentNumber}', DocumentType: {DocumentType}, DeviceId: '{DeviceId}', Status: {Status}",
                    repoTransaction.Id,
                    repoTransaction.DocumentId,
                    repoTransaction.DocumentNumber ?? "NULL",
                    repoTransaction.DocumentType,
                    repoTransaction.DeviceId ?? "NULL",
                    repoTransaction.Status);

                await _queueRepository.EnqueueTransaction(repoTransaction);

                _logger.LogInformation(
                    "Enqueued transaction for document {DocumentId} on device {DeviceId}",
                    invoice.Id, deviceId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error enqueuing transaction for document {DocumentId}",
                    invoice.Id);
                throw;
            }
        }

        public async Task UpdateTransaction(Core.Models.Transaction.QueuedTransaction transaction)
        {
            try
            {
                var repoTransaction = QueueMapper.ToRepository(transaction);
                await _queueRepository.UpdateTransactionStatus(
                    repoTransaction.Id,
                    repoTransaction.Status,
                    repoTransaction.ErrorMessage);

                if (transaction.Status == Core.Models.Transaction.TransactionStatus.Failed)
                {
                    _logger.LogWarning(
                        "Transaction {TransactionId} failed after {RetryCount} attempts. Last error: {ErrorMessage}",
                        transaction.Id,
                        transaction.ProcessingAttempt,
                        transaction.ErrorMessage);
                }
                else if (transaction.Status == Core.Models.Transaction.TransactionStatus.Completed)
                {
                    _logger.LogInformation(
                        "Transaction {TransactionId} completed successfully",
                        transaction.Id);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error updating transaction {TransactionId}",
                    transaction.Id);
                throw;
            }
        }

        public async Task<PagedResult<Core.Models.Transaction.QueuedTransaction>> GetFilteredTransactions(
            string Status,
            string DeviceId,
            DateTime? startDate,
            DateTime? endDate,
            int page = 1,
            int pageSize = 50)
        {
            try
            {
                _logger.LogInformation(
                    "Retrieving filtered transactions. Status: {Status}, DeviceId: {DeviceId}, StartDate: {StartDate}, EndDate: {EndDate}",
                    Status, DeviceId, startDate, endDate);

                // Get filtered transactions from repository
                var (transactions, totalCount) = await _queueRepository.GetFilteredTransactions(
                    Status,
                    DeviceId,
                    startDate,
                    endDate,
                    page,
                    pageSize);

                // Map repository models to interface models
                var mappedTransactions = transactions.Select(QueueMapper.ToInterface).ToList();

                // Calculate total pages
                var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

                return new PagedResult<Core.Models.Transaction.QueuedTransaction>
                {
                    Items = mappedTransactions,
                    TotalItems = totalCount,
                    CurrentPage = page,
                    TotalPages = totalPages
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving filtered transactions");
                throw;
            }
        }

        public async Task<Core.Interfaces.QueueStatistics> GetStatistics(DateTime? startDate = null, DateTime? endDate = null)
        {
            try
            {
                var stats = await _queueRepository.GetQueueStatistics(startDate, endDate);
                var mappedStats = QueueMapper.ToInterface(stats);

                foreach (var kvp in mappedStats.AverageProcessingTimes)
                {
                    if (kvp.Value > _settings.ProcessingTimeThreshold)
                    {
                        await _alertManager.RaiseAlert(new AlertDefinition
                        {
                            AlertId = "SLOW_PROCESSING",
                            Title = "Slow Transaction Processing",
                            Severity = AlertSeverity.Warning,
                            Description = $"Average processing time for {kvp.Key} transactions is {kvp.Value:F2} seconds"
                        }, mappedStats);
                    }
                }

                return mappedStats;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving queue statistics");
                throw;
            }
        }

        public async Task RetryFailedTransactions(DateTime? since = null)
        {
            try
            {
                var cutoffDate = since ?? DateTime.UtcNow.AddHours(-_settings.RetryFailedTransactionsHours);
                var failedTransactions = await _queueRepository.GetFailedTransactions(cutoffDate);

                int maxRetries = 3; // Set the max retry limit
                int retriedCount = 0;

                _logger.LogInformation("Found {Count} failed transactions to retry since {CutoffDate}",
                    failedTransactions.Count, cutoffDate);

                foreach (var transaction in failedTransactions)
                {
                    if (transaction.RetryCount < maxRetries)
                    {
                        // Change status from Failed to Pending for retry
                        transaction.Status = Data.SQLite.TransactionStatus.Pending;
                        transaction.ErrorMessage = null;
                        await _queueRepository.UpdateTransactionStatus(
                            transaction.Id,
                            transaction.Status);

                        _logger.LogInformation(
                            "Reset failed transaction {TransactionId} for document {DocumentId} to Pending status for retry (Retry count: {RetryCount}/{MaxRetries})",
                            transaction.Id,
                            transaction.DocumentId,
                            transaction.RetryCount + 1,
                            maxRetries);

                        retriedCount++;
                    }
                    else
                    {
                        _logger.LogWarning(
                            "Skipping retry for transaction {TransactionId} for document {DocumentId} as it has reached max retry count ({RetryCount}/{MaxRetries})",
                            transaction.Id,
                            transaction.DocumentId,
                            transaction.RetryCount,
                            maxRetries);
                    }
                }

                _logger.LogInformation("Retried {RetriedCount} transactions out of {TotalCount} failed transactions",
                    retriedCount, failedTransactions.Count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrying failed transactions");
                throw;
            }
        }
        public async Task PerformMaintenance()
        {
            try
            {
                await _queueRepository.CleanupOldTransactions(_settings.TransactionRetentionDays);

                var failedTransactions = await _queueRepository.GetFailedTransactions(DateTime.UtcNow.AddDays(-1));

                if (failedTransactions.Any())
                {
                    var groupedFailures = failedTransactions
                        .GroupBy(t => t.ErrorMessage)
                        .Select(g => new
                        {
                            Error = g.Key,
                            Count = g.Count(),
                            Documents = g.Select(t => t.DocumentId).ToList()
                        })
                        .ToList();

                    await _alertManager.RaiseAlert(new AlertDefinition
                    {
                        AlertId = "DAILY_FAILURE_REPORT",
                        Title = "Daily Transaction Failure Report",
                        Severity = AlertSeverity.Warning,
                        Description = $"Found {failedTransactions.Count} failed transactions in the last 24 hours",
                        RequiresAcknowledgment = true
                    }, groupedFailures);
                }

                _logger.LogInformation("Queue maintenance completed successfully");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error performing queue maintenance");
                throw;
            }
        }

        public async Task ValidateQueueHealth()
        {
            try
            {
                var stats = await _queueRepository.GetQueueStatistics();
                var mappedStats = QueueMapper.ToInterface(stats);

                if (mappedStats.AverageProcessingTimes.TryGetValue(Core.Models.Transaction.TransactionStatus.Completed, out double avgTime)
                    && avgTime > _settings.ProcessingTimeThreshold)
                {
                    await _alertManager.RaiseAlert(new AlertDefinition
                    {
                        AlertId = "PROCESSING_DELAY",
                        Title = "Transaction Processing Delays",
                        Severity = AlertSeverity.Warning,
                        Description = $"Average processing time ({avgTime:F2}s) exceeds threshold ({_settings.ProcessingTimeThreshold}s)"
                    }, mappedStats);
                }

                if (mappedStats.StatusCounts.TryGetValue(Core.Models.Transaction.TransactionStatus.Failed, out int failedCount)
                    && mappedStats.StatusCounts.TryGetValue(Core.Models.Transaction.TransactionStatus.Completed, out int completedCount))
                {
                    var totalCount = failedCount + completedCount;
                    if (totalCount > 0)
                    {
                        var failureRate = (double)failedCount / totalCount;
                        if (failureRate > _settings.FailureRateThreshold)
                        {
                            await _alertManager.RaiseAlert(new AlertDefinition
                            {
                                AlertId = "HIGH_FAILURE_RATE",
                                Title = "High Transaction Failure Rate",
                                Severity = AlertSeverity.Critical,
                                Description = $"Current failure rate ({failureRate:P2}) exceeds threshold ({_settings.FailureRateThreshold:P2})"
                            }, mappedStats);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error validating queue health");
                throw;
            }
        }
    }
}