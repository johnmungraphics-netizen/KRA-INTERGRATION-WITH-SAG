using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.SignalR;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Infrastructure.Services.DeviceCommunication;
using SageTIMSIntegration.Core.Models.Alerts;

namespace SageTIMSIntegration.Infrastructure.Services.DeviceCommunication
{
    public class DeviceMonitor : IDeviceMonitor
    {
        private readonly ILogger<DeviceMonitor> _logger;
        private readonly ConnectionPool _connectionPool;
        private readonly IAlertManager _alertManager;
        //private readonly IHubContext<FiscalHub> _hubContext;
        private readonly IHubService _hubService;  // Change to interface

        private readonly Dictionary<string, DeviceHealthInfo> _deviceHealth;
        private readonly SystemSettings _settings;

        private class DeviceHealthInfo
        {
            public DateTime LastSuccessfulCheck { get; set; }
            public int ConsecutiveFailures { get; set; }
            public bool AlertRaised { get; set; }
            public DeviceStatus LastStatus { get; set; }
        }

        public DeviceMonitor(
            ILogger<DeviceMonitor> logger,
            ConnectionPool connectionPool,
            IAlertManager alertManager,
            //IHubContext<FiscalHub> hubContext,
            IHubService hubService,
            SystemSettings settings)
        {
            _logger = logger;
            _connectionPool = connectionPool;
            _alertManager = alertManager;
            _hubService = hubService;
            _settings = settings;
            _deviceHealth = new Dictionary<string, DeviceHealthInfo>();
        }

        public async Task<DeviceHealthReport> GetHealthReport()
        {
            var report = new DeviceHealthReport
            {
                Timestamp = DateTime.UtcNow,
                DeviceStatuses = new Dictionary<string, DeviceHealthStatus>()
            };

            foreach (var kvp in _deviceHealth)
            {
                report.DeviceStatuses[kvp.Key] = new DeviceHealthStatus
                {
                    IsResponding = kvp.Value.ConsecutiveFailures == 0,
                    LastSuccessfulCheck = kvp.Value.LastSuccessfulCheck,
                    ConsecutiveFailures = kvp.Value.ConsecutiveFailures,
                    LastKnownStatus = kvp.Value.LastStatus
                };
            }

            return report;
        }

        public async Task MonitorDevices(IEnumerable<DeviceConfiguration> devices, CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                foreach (var device in devices)
                {
                    await MonitorDevice(device);
                }

                await Task.Delay(_settings.DeviceMonitoringInterval * 1000, cancellationToken);
            }
        }

        public async Task<DeviceStatus> GetStatus(string deviceId)
        {
            try
            {
                if (!_deviceHealth.TryGetValue(deviceId, out var healthInfo))
                {
                    throw new KeyNotFoundException($"Device {deviceId} not found in monitoring system");
                }

                return healthInfo.LastStatus;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting status for device {DeviceId}", deviceId);
                throw;
            }
        }

        private async Task MonitorDevice(DeviceConfiguration device)
        {
            try
            {
                var connection = await _connectionPool.GetConnection(device);
                try
                {
                    var status = await connection.GetStatus();
                    await UpdateDeviceHealth(device, status, true);

                    // Update via service instead of direct hub access
                    await _hubService.UpdateDeviceStatus(device.SerialNumber, status);

                    _logger.LogDebug("Device {DeviceId} health check completed successfully",
                        device.SerialNumber);
                }
                finally
                {
                    await _connectionPool.ReleaseConnection(device.SerialNumber);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error monitoring device {DeviceId}", device.SerialNumber);
                await UpdateDeviceHealth(device, null, false);
            }
        }

        private async Task UpdateDeviceHealth(
            DeviceConfiguration device,
            DeviceStatus status,
            bool success)
        {
            if (!_deviceHealth.TryGetValue(device.SerialNumber, out var health))
            {
                health = new DeviceHealthInfo();
                _deviceHealth[device.SerialNumber] = health;
            }

            if (success)
            {
                // Reset failure count on success
                health.ConsecutiveFailures = 0;
                health.LastSuccessfulCheck = DateTime.UtcNow;
                health.LastStatus = status;

                if (health.AlertRaised)
                {
                    // Clear any existing alerts
                    await _alertManager.RaiseAlert(
                        new AlertDefinition
                        {
                            AlertId = "DEVICE_RECOVERED",
                            Title = "Device Recovered",
                            Severity = AlertSeverity.Info,
                            Description = $"Device {device.SerialNumber} is now responding normally"
                        },
                        new { Device = device, Status = status });

                    health.AlertRaised = false;
                }

                // Check for pending transactions
                if (status.PendingTransactionCount > _settings.PendingTransactionWarningThreshold)
                {
                    await _alertManager.RaiseAlert(
                        new AlertDefinition
                        {
                            AlertId = "HIGH_PENDING_TRANSACTIONS",
                            Title = "High Pending Transaction Count",
                            Severity = AlertSeverity.Warning,
                            Description = $"Device {device.SerialNumber} has {status.PendingTransactionCount} pending transactions"
                        },
                        new { Device = device, Status = status });
                }
            }
            else
            {
                health.ConsecutiveFailures++;

                if (health.ConsecutiveFailures >= _settings.DeviceFailureThreshold && !health.AlertRaised)
                {
                    var timeSinceLastSuccess = DateTime.UtcNow - health.LastSuccessfulCheck;

                    await _alertManager.RaiseAlert(
                        new AlertDefinition
                        {
                            AlertId = "DEVICE_UNRESPONSIVE",
                            Title = "Device Unresponsive",
                            Severity = AlertSeverity.Critical,
                            Description = $"Device {device.SerialNumber} has been unresponsive for {timeSinceLastSuccess.TotalMinutes:F1} minutes",
                            RequiresAcknowledgment = true
                        },
                        new { Device = device, LastStatus = health.LastStatus });

                    health.AlertRaised = true;
                }
            }
        }
    }
}