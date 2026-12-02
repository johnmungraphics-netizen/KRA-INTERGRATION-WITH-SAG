using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Alerts;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;

namespace SageTIMSIntegration.Infrastructure.Services.SignalR
{
    public class FiscalHubSignalR : FiscalHubBase
    {
        private readonly ISignalRConnectionManager _connectionManager;
        private readonly SemaphoreSlim _connectionLock = new SemaphoreSlim(1, 1);
        private bool _disposing;
        private bool _disposed;

        public FiscalHubSignalR(
            ILogger<FiscalHubSignalR> logger,
            ISignalRConnectionManager connectionManager)
            : base(logger)
        {
            _connectionManager = connectionManager;
        }

        public override async Task Start()
        {
            await _connectionLock.WaitAsync();
            try
            {
                if (!_connectionManager.IsConnected)
                {
                    await _connectionManager.StartConnection();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error starting SignalR hub");
                throw;
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        public override async Task Stop()
        {
            await _connectionLock.WaitAsync();
            try
            {
                if (_connectionManager.IsConnected && !_disposing)
                {
                    await _connectionManager.StopConnection();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error stopping SignalR hub");
                throw;
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        public override async Task UpdateTransactionStatus(TransactionStatusUpdate statusUpdate)
        {
            try
            {

                _logger.LogInformation("Broadcasting transaction status update: DocumentId={DocumentId}, Status={Status}, Message={Message}",
           statusUpdate.DocumentId,
           statusUpdate.Status,
           statusUpdate.AdditionalData.TryGetValue("Message", out var message) ? message : "No message");


                if (!_connectionManager.IsConnected)
                {
                    await Start();
                }

                await _connectionManager.Connection.InvokeAsync("UpdateTransactionStatus", statusUpdate);
                _logger.LogDebug("Transaction status update sent for document {DocumentId}", statusUpdate.DocumentId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating transaction status via SignalR");
                // Don't throw to avoid disrupting the main process flow
            }
        }

        public override async Task UpdateDeviceStatus(string deviceId, DeviceStatus status)
        {
            try
            {
                if (!_connectionManager.IsConnected)
                {
                    await Start();
                }

                await _connectionManager.Connection.InvokeAsync("UpdateDeviceStatus", deviceId, status);
                _logger.LogDebug("Device status update sent for device {DeviceId}", deviceId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating device status via SignalR");
                // Don't throw to avoid disrupting the main process flow
            }
        }

        public override async Task NotifyAlert(AlertNotification alert)
        {
            try
            {
                if (!_connectionManager.IsConnected)
                {
                    await Start();
                }

                await _connectionManager.Connection.InvokeAsync("NotifyAlert", alert);
                _logger.LogInformation("Alert notification sent: {AlertId} - {Title}", alert.AlertId, alert.Title);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error sending alert notification via SignalR");
                // Don't throw to avoid disrupting the main process flow
            }
        }

        public override async Task BroadcastQueueStatistics(QueueStatistics statistics)
        {
            try
            {
                if (!_connectionManager.IsConnected)
                {
                    await Start();
                }

                await _connectionManager.Connection.InvokeAsync("BroadcastQueueStatistics", statistics);
                _logger.LogDebug("Queue statistics broadcasted. Pending: {PendingCount}", statistics.TotalPending);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error broadcasting queue statistics via SignalR");
                // Don't throw to avoid disrupting the main process flow
            }
        }

        public override async Task BroadcastSystemInfo(SystemHealthInfo healthInfo)
        {
            try
            {
                if (!_connectionManager.IsConnected)
                {
                    await Start();
                }

                await _connectionManager.Connection.InvokeAsync("BroadcastSystemInfo", healthInfo);
                _logger.LogDebug("System health info broadcasted. Status: {Status}", healthInfo.Status);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error broadcasting system health info via SignalR");
                // Don't throw to avoid disrupting the main process flow
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;

            if (disposing)
            {
                _disposing = true;
                try
                {
                    if (_connectionManager.IsConnected)
                    {
                        _connectionManager.StopConnection().Wait();
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error during SignalR hub disposal");
                }
                finally
                {
                    _connectionLock.Dispose();
                }
            }

            _disposed = true;
        }

        ~FiscalHubSignalR()
        {
            Dispose(false);
        }
    }
}