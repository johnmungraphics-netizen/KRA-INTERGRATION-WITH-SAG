// Infrastructure/Services/SignalR/DeviceBroadcastService.cs
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;
using SageTIMSIntegration.Infrastructure.Services.SignalR;
using static Microsoft.EntityFrameworkCore.DbLoggerCategory;

// Infrastructure / Services / SignalR / DeviceBroadcastService.cs
// Infrastructure/Services/SignalR/DeviceBroadcastService.cs
namespace SageTIMSIntegration.Infrastructure.Services.SignalR
{
    public class DeviceBroadcastService : IDeviceBroadcastService
    {
        private readonly ISignalRConnectionManager _connectionManager;
        private readonly ILogger<DeviceBroadcastService> _logger;

        public DeviceBroadcastService(
            ISignalRConnectionManager connectionManager,
            ILogger<DeviceBroadcastService> logger)
        {
            _connectionManager = connectionManager;
            _logger = logger;
        }

        public async Task BroadcastDeviceStatus(string deviceId, DeviceStatus status)
        {
            try
            {
                await _connectionManager.EnsureConnected();
                var connection = _connectionManager.GetConnection();

                await connection.InvokeAsync("UpdateDeviceStatus", deviceId, status);

                _logger.LogInformation(
                    "Device status broadcast for device {DeviceId}",
                    deviceId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to broadcast device status for {DeviceId}",
                    deviceId);
                throw;
            }
        }

        public async Task BroadcastTransactionStatus(TransactionStatusUpdate statusUpdate)
        {
            try
            {
                await _connectionManager.EnsureConnected();
                var connection = _connectionManager.GetConnection();

                await connection.InvokeAsync("UpdateTransactionStatus", statusUpdate);

                _logger.LogInformation(
                    "Transaction status broadcast - Document: {DocumentId}, Status: {Status}, Device: {DeviceId}",
                    statusUpdate.DocumentId,
                    statusUpdate.Status,
                    statusUpdate.DeviceId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to broadcast transaction status for Document: {DocumentId}",
                    statusUpdate.DocumentId);
                throw;
            }
        }
    }
}