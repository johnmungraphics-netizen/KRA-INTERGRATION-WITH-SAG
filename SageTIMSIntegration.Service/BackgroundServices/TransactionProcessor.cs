using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Alerts;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;
using SageTIMSIntegration.Infrastructure.Data.SQLServer;
using SageTIMSIntegration.Infrastructure.Services.ServicesManager;
using SageTIMSIntegration.Infrastructure.Services.QRCode;
using System.Collections.Concurrent;
using System.Diagnostics;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static SageTIMSIntegration.Infrastructure.Data.SQLServer.DatabaseContext;

namespace SageTIMSIntegration.Service.BackgroundServices
{
    public class TransactionProcessor : BackgroundService
    {
        private readonly ILogger<TransactionProcessor> _logger;
        private readonly DatabaseContext _databaseContext;
        private readonly IDeviceManager _deviceManager;
        private readonly IQueueManager _queueManager;
        private readonly RetryManager _retryManager;
        private readonly IAlertManager _alertManager;
        private readonly ValidationService _validationService;
        private readonly QRCodeGenerator _qrCodeGenerator;
        private readonly SystemSettings _settings;
        private readonly IFiscalHub _fiscalHub;
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _locationLocks;
        private readonly SemaphoreSlim _pollingSemaphore;
        private CancellationTokenSource _processingCts;
        private Task _processingTask;
        private long _lastChangeVersion;
        private DateTime _lastStatsUpdate;
        private readonly TimeSpan _statsUpdateInterval = TimeSpan.FromMinutes(5);

        public TransactionProcessor(
            ILogger<TransactionProcessor> logger,
            DatabaseContext databaseContext,
            IDeviceManager deviceManager,
            IQueueManager queueManager,
            RetryManager retryManager,
            IAlertManager alertManager,
            ValidationService validationService,
            QRCodeGenerator qrCodeGenerator,
            SystemSettings settings,
            IFiscalHub fiscalHub)
        {
            _logger = logger;
            _databaseContext = databaseContext;
            _deviceManager = deviceManager;
            _queueManager = queueManager;
            _retryManager = retryManager;
            _alertManager = alertManager;
            _validationService = validationService;
            _qrCodeGenerator = qrCodeGenerator;
            _settings = settings;
            _fiscalHub = fiscalHub;
            _locationLocks = new ConcurrentDictionary<string, SemaphoreSlim>();
            _pollingSemaphore = new SemaphoreSlim(1, 1);
            _lastChangeVersion = 0;
            _lastStatsUpdate = DateTime.MinValue;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Transaction Processor starting");

            try
            {
                // Initialize the device manager (initialize it if it's DeviceService)
                var deviceManager = _deviceManager as DeviceService;
                if (deviceManager != null)
                {
                    await deviceManager.Initialize();
                }

                // Start the processing task
                _processingCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                _processingTask = ProcessTransactionsAsync(_processingCts.Token);

                // Wait for the processing task to complete
                await _processingTask;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled exception in transaction processor");
            }
            finally
            {
                _logger.LogInformation("Transaction Processor stopped");
            }
        }
        private async Task ProcessTransactionsAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                // Try to acquire the polling semaphore to prevent concurrent polling
                if (await _pollingSemaphore.WaitAsync(0, cancellationToken))
                {
                    try
                    {
                        var startTime = Stopwatch.StartNew();

                        // Get current change tracking version
                        var currentVersion = await _databaseContext.GetCurrentChangeTrackingVersion();

                        // Get pending documents directly from queue stored procedure
                        var changes = await _databaseContext.GetPendingDocumentsFromQueue(_settings.BatchSize);

                        // ADDED: Get pending transactions from SQLite queue
                        var pendingTransactions = await _queueManager.GetNextBatch(_settings.BatchSize);

                        // Convert the pending QueuedTransaction objects back to InvoiceData
                        var pendingDocuments = new List<InvoiceData>();
                        foreach (var transaction in pendingTransactions)
                        {
                            // Only add if the document is not already in the changes list
                            if (!changes.Any(c => c.Id == transaction.DocumentId) && transaction.Data != null)
                            {
                                pendingDocuments.Add(transaction.Data);
                                _logger.LogInformation("Added pending transaction {TransactionId} for document {DocumentId} from SQLite queue for reprocessing (Retry count: {RetryCount})",
                                    transaction.Id, transaction.DocumentId, transaction.ProcessingAttempt);
                            }
                        }

                        // Combine both sources of pending documents
                        changes.AddRange(pendingDocuments);

                        _logger.LogInformation("Found {DocumentCount} documents to process (SAGE: {SageCount}, SQLite: {SqliteCount})",
                            changes.Count, changes.Count - pendingDocuments.Count, pendingDocuments.Count);

                        if (startTime.ElapsedMilliseconds > 500)
                        {
                            _logger.LogWarning("Change detection exceeded target time: {Time}ms",
                                startTime.ElapsedMilliseconds);
                        }

                        if (changes.Any())
                        {
                            // Group documents by location for more efficient processing
                            var documentsByLocation = changes
                                .GroupBy(doc => doc.Location ?? "unknown")
                                .ToDictionary(g => g.Key, g => g.ToList());

                            var processingTasks = new List<Task>();

                            // Process each location group as a batch
                            foreach (var locationGroup in documentsByLocation)
                            {
                                var locationLock = _locationLocks.GetOrAdd(
                                    locationGroup.Key,
                                    _ => new SemaphoreSlim(1, 1)
                                );

                                var task = ProcessLocationBatchAsync(locationGroup.Key, locationGroup.Value, locationLock, cancellationToken);
                                processingTasks.Add(task);
                            }

                            // Wait for all location processing to complete, but with timeout
                            await Task.WhenAll(processingTasks);

                            // Update change tracking version
                            _lastChangeVersion = currentVersion;
                        }

                        // Update statistics periodically
                        if (DateTime.UtcNow - _lastStatsUpdate > _statsUpdateInterval)
                        {
                            await UpdateSystemStatisticsAsync(cancellationToken);
                            _lastStatsUpdate = DateTime.UtcNow;
                        }

                        // Enforce polling interval
                        var processingTime = startTime.ElapsedMilliseconds;
                        var waitTime = _settings.PollingIntervalSeconds * 1000 - (int)processingTime;
                        if (waitTime > 0)
                        {
                            await Task.Delay(waitTime, cancellationToken);
                        }
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        // Normal cancellation, just exit
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error in transaction processing loop");
                        await Task.Delay(1000, cancellationToken);
                    }
                    finally
                    {
                        // Always release the polling semaphore when done
                        _pollingSemaphore.Release();
                    }
                }
                else
                {
                    // Previous polling cycle is still running, wait before checking again
                    await Task.Delay(100, cancellationToken);
                }
            }
        }
        private async Task ProcessLocationBatchAsync(string location, List<InvoiceData> documents,
            SemaphoreSlim locationLock, CancellationToken cancellationToken)
        {
            try
            {
                // Acquire the lock for this location
                await locationLock.WaitAsync(cancellationToken);

                _logger.LogInformation("Processing batch of {Count} documents for location {Location}",
                    documents.Count, location);

                // Create a dependency map for credit notes to their base invoices
                var baseInvoiceDependencies = new Dictionary<int, int>(); // Credit Note ID -> Base Invoice ID
                var documentsById = documents.ToDictionary(d => d.Id);

                // First pass: identify dependencies
                foreach (var document in documents.Where(d => d.DocType == 1)) // Credit Notes
                {
                    if (document.iLinkedDocID.HasValue && document.iLinkedDocID.Value > 0)
                    {
                        // Check if the base invoice is part of this batch
                        if (documentsById.ContainsKey(document.iLinkedDocID.Value))
                        {
                            baseInvoiceDependencies[document.Id] = document.iLinkedDocID.Value;
                        }
                    }
                    else if (!string.IsNullOrEmpty(document.DeliveryNote))
                    {
                        // Try to find base invoice by number in this batch
                        var baseInvoice = documents.FirstOrDefault(d =>
                            (d.DocType == 4 || d.DocType == 6) && // Invoice 
                            d.InvoiceNumber == document.DeliveryNote);

                        if (baseInvoice != null)
                        {
                            baseInvoiceDependencies[document.Id] = baseInvoice.Id;
                        }
                    }
                }

                // Create processing order:
                // 1. First, all regular invoices and credit notes without dependencies
                // 2. Then, credit notes with dependencies in order
                var processingOrder = new List<InvoiceData>();

                // First, add all regular invoices
                processingOrder.AddRange(documents.Where(d => d.DocType == 4 || d.DocType == 6));

                // Then add credit notes that don't depend on invoices in this batch
                processingOrder.AddRange(documents.Where(d =>
                    d.DocType == 1 && !baseInvoiceDependencies.ContainsKey(d.Id)));

                // Finally, add credit notes with dependencies
                processingOrder.AddRange(documents.Where(d =>
                    d.DocType == 1 && baseInvoiceDependencies.ContainsKey(d.Id)));

                // Track which documents have been successfully processed
                var successfullyProcessed = new HashSet<int>();

                // Process each document in sequence
                foreach (var document in processingOrder)
                {
                    if (cancellationToken.IsCancellationRequested)
                        break;

                    // Skip processing credit notes if their base invoice in this batch failed
                    if (document.DocType == 1 && baseInvoiceDependencies.TryGetValue(document.Id, out var baseInvoiceId))
                    {
                        if (!successfullyProcessed.Contains(baseInvoiceId))
                        {
                            _logger.LogWarning("Skipping credit note {DocumentId} because its base invoice {BaseInvoiceId} has not been processed successfully in this batch",
                                document.Id, baseInvoiceId);
                            await _databaseContext.UpdateTransactionStatus(document.Id, "SKIPPED", $"Skipping credit note {document.Id} because its base invoice {baseInvoiceId} has not been processed successfully in this batch");
                            continue;
                        }
                    }

                    var transaction = ConvertToQueuedTransaction(document);


                    // Add detailed logging of document and transaction data before enqueuing
                    _logger.LogInformation(
                        "Preparing to enqueue transaction - DocumentId: {DocumentId}, InvoiceNumber: '{InvoiceNumber}', DocType: {DocType}, Location: '{Location}', DeviceId: '{DeviceId}'",
                        document.Id,
                        document.InvoiceNumber ?? "NULL",
                        document.DocType,
                        document.Location ?? "NULL",
                        transaction.Location ?? "NULL");
                    try
                    {
                        // FIX: First enqueue the transaction in the SQLite database
                        await _queueManager.EnqueueTransaction(document, transaction.Location);

                        // Now get the transaction with the proper SQLite ID
                        transaction = await _queueManager.GetTransaction(document.Id);

                        if (transaction == null)
                        {
                            _logger.LogError("Failed to retrieve transaction {DocumentId} from queue after enqueueing", document.Id);
                            continue;
                        }


                        // Process the transaction


                        await ProcessTransaction(transaction, cancellationToken);

                        // If successful, add to the set of successfully processed documents
                        if (transaction.Status == TransactionStatus.Completed)
                        {
                            successfullyProcessed.Add(document.Id);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error processing transaction for document {DocumentId}", document.Id);

                        // Send error notification
                        var statusUpdate = new TransactionStatusUpdate
                        {
                            DocumentId = document.Id,
                            Status = TransactionStatus.Failed,
                            ErrorMessage = $"Processing failed: {ex.Message}",
                            Timestamp = DateTime.UtcNow
                        };
                        await _fiscalHub.UpdateTransactionStatus(statusUpdate);
                    }
                }
            }
            finally
            {
                // Release the lock
                locationLock.Release();
            }
        }

        private QueuedTransaction ConvertToQueuedTransaction(InvoiceData invoiceData)
        {
            DocumentType docType;
            if (invoiceData.DocType == 1)
                docType = DocumentType.CreditNote;
            else if (invoiceData.DocType == 4 || invoiceData.DocType == 6)
                docType = DocumentType.Invoice;
            else
                docType = DocumentType.Invoice; // Default fallback

            return new QueuedTransaction
            {
                DocumentId = invoiceData.Id,
                DocumentNumber = invoiceData.InvoiceNumber,
                DocumentType = docType,
                Location = invoiceData.Location,
                Data = invoiceData,
                ProcessingAttempt = invoiceData.ProcessingAttempts,
                Status = TransactionStatus.Pending,
                CreatedAt = DateTime.UtcNow
            };
        }

        private async Task ProcessTransaction(QueuedTransaction transaction, CancellationToken cancellationToken)
        {
            var processingTimer = Stopwatch.StartNew();
            var performanceLog = new Dictionary<string, long>();

            try
            {
                _logger.LogInformation(
                    "Processing transaction {DocumentId} ({DocumentNumber}) at location {Location}",
                    transaction.DocumentId, transaction.DocumentNumber, transaction.Location);

                // Get all credit note validation and base invoice info upfront for credit notes
                CreditNoteValidationResult creditNoteInfo = null;
                if (transaction.DocumentType == DocumentType.CreditNote)
                {
                    creditNoteInfo = await _databaseContext.ValidateAndGetBaseInvoice(transaction.DocumentId);

                    // If validation failed, throw appropriate exception
                    if (!creditNoteInfo.IsValid)
                    {
                        throw new ValidationException(creditNoteInfo.ValidationMessage);
                    }

                    // Update location if needed
                    if (string.IsNullOrEmpty(transaction.Data.Location) && !string.IsNullOrEmpty(creditNoteInfo.BaseLocation))
                    {
                        transaction.Data.Location = creditNoteInfo.BaseLocation;
                        transaction.Location = creditNoteInfo.BaseLocation;
                        _logger.LogInformation("Updated credit note {DocumentId} location to {Location} from base invoice",
                            transaction.DocumentId, creditNoteInfo.BaseLocation);
                    }
                }

                // Update status to Processing
                var statusUpdate = new TransactionStatusUpdate
                {
                    DocumentId = transaction.DocumentId,
                    Status = TransactionStatus.Processing,
                    Timestamp = DateTime.UtcNow
                };
                statusUpdate.AdditionalData["Message"] = "Validating document";
                await _fiscalHub.UpdateTransactionStatus(statusUpdate);

                // Validation phase (0.5s target)
                if (creditNoteInfo == null)
                {
                    // Regular validation for non-credit notes
                    await _validationService.ValidateTransaction(transaction);
                }
                else
                {
                    // Skip credit note validation (already done), just validate document basics
                    await _validationService.ValidateDocumentOnly(transaction);
                }
                performanceLog["validation"] = processingTimer.ElapsedMilliseconds;

                if (processingTimer.ElapsedMilliseconds > 500)
                {
                    _logger.LogWarning("Validation exceeded target time: {Time}ms",
                        processingTimer.ElapsedMilliseconds);
                }

                // Update status - validation passed
                statusUpdate = new TransactionStatusUpdate
                {
                    DocumentId = transaction.DocumentId,
                    Status = TransactionStatus.Processing,
                    Timestamp = DateTime.UtcNow
                };
                statusUpdate.AdditionalData["Message"] = "Getting device for location";
                await _fiscalHub.UpdateTransactionStatus(statusUpdate);

                // Device selection phase (modified to use existing validation data)
                ITremolConnection device;
                if (creditNoteInfo != null && !string.IsNullOrEmpty(creditNoteInfo.BaseDeviceNo))
                {
                    // Use the device specified in the credit note validation
                    _logger.LogInformation("Using device {DeviceId} from base invoice for credit note {DocumentId}",
                        creditNoteInfo.BaseDeviceNo, transaction.DocumentId);

                    device = await _deviceManager.GetDevice(creditNoteInfo.BaseDeviceNo);
                    if (device == null)
                    {
                        throw new Exception($"Device {creditNoteInfo.BaseDeviceNo} specified for credit note not found");
                    }
                }
                else
                {
                    // Standard device selection based on location
                    _logger.LogInformation("Selecting device based on location {Location} for document {DocumentId}",
                        transaction.Location, transaction.DocumentId);

                    device = await _deviceManager.GetDeviceForLocation(transaction.Location);
                }
                performanceLog["device_selection"] = processingTimer.ElapsedMilliseconds - performanceLog["validation"];

                // Update status - device selected
                statusUpdate = new TransactionStatusUpdate
                {
                    DocumentId = transaction.DocumentId,
                    Status = TransactionStatus.Processing,
                    Timestamp = DateTime.UtcNow
                };
                statusUpdate.AdditionalData["Message"] = "Sending to fiscal device";
                _logger.LogInformation("Status update for document {DocumentId}: {Message}",
                    transaction.DocumentId,
                    statusUpdate.AdditionalData["Message"]);
                await _fiscalHub.UpdateTransactionStatus(statusUpdate);

                // Fiscalization phase (3s target)
                FiscalResult result;

                if (transaction.DocumentType == DocumentType.CreditNote)
                {
                    // Use the CUIN from the validation info we already have
                    _logger.LogInformation("Processing credit note {DocumentId} with base invoice CUIN {BaseCUIN}",
                        transaction.DocumentId, creditNoteInfo.BaseCUIN);

                    result = await device.ProcessCreditNote(transaction.Data, creditNoteInfo.BaseCUIN);
                }
                else
                {
                    result = await device.ProcessInvoice(transaction.Data);
                }

                performanceLog["fiscalization"] = processingTimer.ElapsedMilliseconds -
                    performanceLog["validation"] - performanceLog["device_selection"];

                if (processingTimer.ElapsedMilliseconds > 3500)
                {
                    _logger.LogWarning("Device communication exceeded target time: {Time}ms",
                        processingTimer.ElapsedMilliseconds);
                }

                // Update status - device communication completed
                statusUpdate = new TransactionStatusUpdate
                {
                    DocumentId = transaction.DocumentId,
                    Status = TransactionStatus.Processing,
                    Timestamp = DateTime.UtcNow
                };
                statusUpdate.AdditionalData["Message"] = "Generating QR code";
                await _fiscalHub.UpdateTransactionStatus(statusUpdate);

                // QR Code generation (0.5s target)
                var qrCodeTimer = Stopwatch.StartNew();
                var qrCodePath = await _qrCodeGenerator.GenerateQRCode(
                    result.QRCodeData,
                    transaction.DocumentId.ToString());

                result.QRCodePath = qrCodePath;
                performanceLog["qr_code"] = qrCodeTimer.ElapsedMilliseconds;

                // Update status - QR code generated
                statusUpdate = new TransactionStatusUpdate
                {
                    DocumentId = transaction.DocumentId,
                    Status = TransactionStatus.Processing,
                    Timestamp = DateTime.UtcNow
                };
                statusUpdate.AdditionalData["Message"] = "Updating fiscal status";
                await _fiscalHub.UpdateTransactionStatus(statusUpdate);

                // Update phase (0.5s target)
                var updateTimer = Stopwatch.StartNew();
                await _databaseContext.UpdateFiscalizationResult(transaction.DocumentId, result);
                performanceLog["database_update"] = updateTimer.ElapsedMilliseconds;

                // Final status update
                transaction.Status = TransactionStatus.Completed;
                await _queueManager.UpdateTransaction(transaction);

                statusUpdate = new TransactionStatusUpdate
                {
                    DocumentId = transaction.DocumentId,
                    Status = TransactionStatus.Completed,
                    ProcessingAttempt = transaction.ProcessingAttempt,
                    Timestamp = DateTime.UtcNow
                };
                statusUpdate.AdditionalData["Message"] = "Fiscalization completed successfully";
                statusUpdate.AdditionalData["QRCodeUrl"] = qrCodePath;
                statusUpdate.AdditionalData["CUIN"] = result.CUIN;
                statusUpdate.AdditionalData["ProcessingTime"] = processingTimer.ElapsedMilliseconds;

                await _fiscalHub.UpdateTransactionStatus(statusUpdate);

                var totalTime = processingTimer.ElapsedMilliseconds;
                if (totalTime > _settings.ProcessingTimeThreshold)
                {
                    _logger.LogWarning("Total processing exceeded target time: {Time}ms (Validation: {ValidationTime}ms, Device: {DeviceTime}ms, QR: {QRTime}ms, Update: {UpdateTime}ms)",
                        totalTime,
                        performanceLog["validation"],
                        performanceLog["fiscalization"],
                        performanceLog["qr_code"],
                        performanceLog["database_update"]);

                    if (totalTime > _settings.ProcessingTimeThreshold * 2)
                    {
                        // Raise performance alert for significantly slow processing
                        await _alertManager.RaiseAlert(new AlertDefinition
                        {
                            AlertId = "SLOW_PROCESSING",
                            Title = "Slow Transaction Processing",
                            Severity = AlertSeverity.Warning,
                            Description = $"Transaction {transaction.DocumentId} processed in {totalTime}ms, exceeding threshold of {_settings.ProcessingTimeThreshold}ms"
                        }, performanceLog);
                    }
                }
                else
                {
                    _logger.LogInformation("Transaction {DocumentId} processed successfully in {Time}ms",
                        transaction.DocumentId, totalTime);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing transaction {TransactionId} for location {Location}",
                    transaction.DocumentId, transaction.Location);

                await HandleTransactionError(transaction, ex);
            }
        }
        private async Task HandleTransactionError(QueuedTransaction transaction, Exception ex)
        {
            try
            {
                transaction.ProcessingAttempt++;
                transaction.ErrorMessage = ex.Message;

                // UPDATED: Always set to Failed when an error occurs
                transaction.Status = TransactionStatus.Failed;

                await _queueManager.UpdateTransaction(transaction);

                // Update status via SignalR
                var statusUpdate = new TransactionStatusUpdate
                {
                    DocumentId = transaction.DocumentId,
                    Status = transaction.Status,
                    ErrorMessage = ex.Message,
                    Timestamp = DateTime.UtcNow,
                    ProcessingAttempt = transaction.ProcessingAttempt
                };

                await _fiscalHub.UpdateTransactionStatus(statusUpdate);

                _logger.LogError("Transaction {DocumentId} failed: {ErrorMessage} (Retry count: {RetryCount})",
                    transaction.DocumentId, ex.Message, transaction.ProcessingAttempt);

                // If retry count is high enough, raise an alert
                if (transaction.ProcessingAttempt >= _settings.MaxRetries)
                {
                    _logger.LogError("Transaction {DocumentId} has reached max retry count ({RetryCount}/{MaxRetries})",
                        transaction.DocumentId, transaction.ProcessingAttempt, _settings.MaxRetries);

                    await _alertManager.RaiseAlert(new AlertDefinition
                    {
                        AlertId = "TRANSACTION_FAILED",
                        Title = "Transaction Failed",
                        Severity = AlertSeverity.Critical,
                        Description = $"Transaction {transaction.DocumentId} for location {transaction.Location} failed after {transaction.ProcessingAttempt} retries: {ex.Message}"
                    }, transaction);
                }

                // Update database status - handle SQL errors gracefully
                try
                {
                    await _databaseContext.UpdateTransactionStatus(
                       transaction.DocumentId,
                       transaction.Status == TransactionStatus.Failed ? "FAILED" : "SKIPPED",
                       ex.Message);
                }
                catch (System.Data.SqlClient.SqlException sqlEx)
                {
                    // If transaction ID not found, log warning but don't propagate error
                    if (sqlEx.Message.Contains("Transaction ID not found"))
                    {
                        _logger.LogWarning("Could not update SQL database status for transaction {DocumentId}: Transaction ID not found",
                            transaction.DocumentId);
                    }
                    else
                    {
                        _logger.LogError(sqlEx, "SQL error updating transaction status for {DocumentId}", transaction.DocumentId);
                    }
                }
                catch (Exception updateEx)
                {
                    _logger.LogError(updateEx, "Error updating database status for transaction {DocumentId}", transaction.DocumentId);
                }
            }
            catch (Exception updateEx)
            {
                _logger.LogError(updateEx, "Error handling transaction error for {DocumentId}", transaction.DocumentId);
            }
        }

        private async Task UpdateSystemStatisticsAsync(CancellationToken cancellationToken)
        {
            try
            {
                // Get queue statistics
                var stats = await _queueManager.GetStatistics();

                // Get device metrics
                var devices = await _deviceManager.GetAllDevices();
                var activeDevices = new List<string>();
                var deviceStatuses = new Dictionary<string, DeviceStatus>();

                foreach (var device in devices.Where(d => d.IsActive))
                {
                    try
                    {
                        var status = await _deviceManager.GetStatus(device.SerialNumber);
                        if (status.IsOnline)
                        {
                            activeDevices.Add(device.SerialNumber);
                            deviceStatuses[device.SerialNumber] = status;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Error getting status for device {DeviceId}", device.SerialNumber);
                    }
                }

                // Get database info
                var dbStats = await _databaseContext.CheckSystemHealth();

                // Broadcast stats
                await _fiscalHub.BroadcastQueueStatistics(stats);

                // Broadcast system info
                await _fiscalHub.BroadcastSystemInfo(new SystemHealthInfo
                {
                    Status = activeDevices.Count > 0 ? "Healthy" : "Unhealthy",
                    Timestamp = DateTime.UtcNow,
                    Metrics = new Dictionary<string, string>
                    {
                        ["PendingTransactions"] = stats.TotalPending.ToString(),
                        ["FailedTransactions"] = stats.TotalFailed.ToString(),
                        ["ProcessedTransactions"] = stats.TotalProcessed.ToString(),
                        ["AverageProcessingTime"] = stats.AverageProcessingTimes
                            .GetValueOrDefault(TransactionStatus.Completed, 0).ToString("F2")
                    },
                    ActiveDevices = activeDevices,
                    PendingTransactions = stats.TotalPending,
                    DatabaseSize = dbStats?.DatabaseInfo?.CurrentVersion ?? 0
                });

                _logger.LogInformation("System statistics updated. Pending: {Pending}, Active devices: {ActiveDevices}",
                    stats.TotalPending, activeDevices.Count);

                // Broadcast device statuses
                foreach (var deviceStatus in deviceStatuses)
                {
                    await _fiscalHub.UpdateDeviceStatus(deviceStatus.Key, deviceStatus.Value);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating system statistics");
            }
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("Stopping Transaction Processor");

            // Cancel the processing task
            _processingCts?.Cancel();

            // Wait for processing to complete with timeout
            if (_processingTask != null)
            {
                var completedTask = await Task.WhenAny(_processingTask, Task.Delay(5000, cancellationToken));
                if (completedTask != _processingTask)
                {
                    _logger.LogWarning("Transaction Processor did not stop gracefully within timeout");
                }
            }

            await base.StopAsync(cancellationToken);
        }

        public override void Dispose()
        {
            _processingCts?.Dispose();
            _pollingSemaphore.Dispose();

            foreach (var locationLock in _locationLocks.Values)
            {
                locationLock.Dispose();
            }

            base.Dispose();
        }
    }
}