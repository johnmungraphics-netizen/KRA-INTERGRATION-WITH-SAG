using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Alerts;
using SageTIMSIntegration.Core.Models.Device;
//using SageTIMSIntegration.Core.Services;
using SageTIMSIntegration.Infrastructure.Data.SQLite;
using SageTIMSIntegration.Infrastructure.Services.QRCode;
using SageTIMSIntegration.Infrastructure.Services.ServicesManager;
using static SageTIMSIntegration.Infrastructure.Services.ServicesManager.AlertManager;

namespace SageTIMSIntegration.Service.BackgroundServices
{
    public class MaintenanceService : BackgroundService
    {
        private readonly ILogger<MaintenanceService> _logger;
        private readonly QRCodeGenerator _qrCodeGenerator;
        private readonly IQueueManager _queueManager;
        private readonly ConfigurationRepository _configRepo;
        private readonly IAlertManager _alertManager;  // Change field type
        private readonly SystemSettings _settings;

        public MaintenanceService(
            ILogger<MaintenanceService> logger,
            QRCodeGenerator qrCodeGenerator,
            IQueueManager queueManager,        // Change to interface
            ConfigurationRepository configRepo,
            IAlertManager alertManager,  // Change to interface
            SystemSettings settings)
        {
            _logger = logger;
            _qrCodeGenerator = qrCodeGenerator;
            _queueManager = queueManager;
            _configRepo = configRepo;
            _alertManager = alertManager;
            _settings = settings;
        }
        
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Maintenance service started");
    
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await PerformMaintenance();
            
                    try
                    {
                        // Wait for the next maintenance cycle or until cancellation
                        await Task.Delay(_settings.MaintenanceInterval * 1000, stoppingToken);
                    }
                    catch (TaskCanceledException)
                    {
                        // This is normal during shutdown, don't treat as an error
                        _logger.LogInformation("Maintenance service is shutting down");
                        break; // Exit the loop cleanly
                    }
                }
                catch (OperationCanceledException)
                {
                    // Also normal during shutdown
                    _logger.LogInformation("Maintenance operation was canceled during shutdown");
                    break;
                }
                catch (Exception ex)
                {
                    // This is for actual errors, not cancellation
                    _logger.LogError(ex, "Error in maintenance service");
            
                    try
                    {
                        await Task.Delay(5000, stoppingToken); // Brief delay before retry
                    }
                    catch (TaskCanceledException)
                    {
                        // If cancellation happens during error recovery, exit cleanly
                        _logger.LogInformation("Maintenance service is shutting down during error recovery");
                        break;
                    }
                }
            }
    
            _logger.LogInformation("Maintenance service stopped");
        }

        // protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        // {
        //     while (!stoppingToken.IsCancellationRequested)
        //     {
        //         try
        //         {
        //             await PerformMaintenance();
        //             await Task.Delay(_settings.MaintenanceInterval * 1000, stoppingToken);
        //         }
        //         catch (Exception ex)
        //         {
        //             _logger.LogError(ex, "Error in maintenance service");
        //             await Task.Delay(5000, stoppingToken); // Brief delay before retry
        //         }
        //     }
        // }

        private async Task PerformMaintenance()
        {
            _logger.LogInformation("Starting maintenance tasks");

            // 1. Clean up old QR codes
            await CleanupQRCodes();

            // 2. Process transaction queue maintenance
            await ProcessQueueMaintenance();

            // 3. Database maintenance
            await PerformDatabaseMaintenance();

            // 4. Configuration checks
            await ValidateConfiguration();

            _logger.LogInformation("Maintenance tasks completed");
        }

        private async Task CleanupQRCodes()
        {
            try
            {
                await _qrCodeGenerator.CleanupOldQRCodes(_settings.QRCodeRetentionDays);
                _logger.LogInformation("QR code cleanup completed");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cleaning up QR codes");
                await _alertManager.RaiseAlert(
                    new AlertDefinition
                    {
                        AlertId = "QR_CLEANUP_ERROR",
                        Title = "QR Code Cleanup Error",
                        Severity = SageTIMSIntegration.Core.Models.Alerts.AlertSeverity.Warning,
                        Description = "Error cleaning up old QR codes"
                    }, ex);
            }
        }

        private async Task ProcessQueueMaintenance()
        {
            try
            {
                // Clean up old completed/failed transactions
                await _queueManager.PerformMaintenance();

                // Retry failed transactions
                await _queueManager.RetryFailedTransactions();

                // Validate queue health
                await _queueManager.ValidateQueueHealth();

                _logger.LogInformation("Queue maintenance completed");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error performing queue maintenance");
                await _alertManager.RaiseAlert(
                    new AlertDefinition
                    {
                        AlertId = "QUEUE_MAINTENANCE_ERROR",
                        Title = "Queue Maintenance Error",
                        Severity = SageTIMSIntegration.Core.Models.Alerts.AlertSeverity.Warning,
                        Description = "Error performing queue maintenance"
                    }, ex);
            }
        }

        private async Task PerformDatabaseMaintenance()
        {
            try
            {
                // Vacuum SQLite database
                await _configRepo.VacuumDatabase();

                // Check database size
                var dbSize = await _configRepo.GetDatabaseSize();
                if (dbSize > _settings.DatabaseSizeWarningThreshold)
                {

                    await _alertManager.RaiseAlert(
                        new AlertDefinition
                        {
                            AlertId = "DATABASE_SIZE_WARNING",
                            Title = "Database Size Warning",
                            Severity = SageTIMSIntegration.Core.Models.Alerts.AlertSeverity.Warning,
                            Description = $"Database size ({dbSize / 1024 / 1024:F2} MB) exceeds warning threshold"
                        },
                        new { DatabaseSize = dbSize });
                }

                _logger.LogInformation("Database maintenance completed");
                _logger.LogInformation($"Database size warning threshold: {_settings.DatabaseSizeWarningThreshold}");

            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error performing database maintenance");
                await _alertManager.RaiseAlert(
                    new AlertDefinition
                    {
                        AlertId = "DATABASE_MAINTENANCE_ERROR",
                        Title = "Database Maintenance Error",
                        Severity = SageTIMSIntegration.Core.Models.Alerts.AlertSeverity.Warning,
                        Description = "Error performing database maintenance"
                    }, ex);
            }
        }

        private async Task ValidateConfiguration()
        {
            try
            {
                var settings = await _configRepo.GetSystemSettings();

                // Validate critical settings
                if (settings.PollingIntervalSeconds < 1)
                {
                    await _alertManager.RaiseAlert(
                        new AlertDefinition
                        {
                            AlertId = "INVALID_POLLING_INTERVAL",
                            Title = "Invalid Polling Interval",
                            Severity = SageTIMSIntegration.Core.Models.Alerts.AlertSeverity.Warning,
                            Description = "Polling interval must be at least 1 second"
                        }, settings);
                }

                // Check device configurations
                var devices = await _configRepo.GetDeviceConfigurations();
                if (!devices.Any())
                {
                    await _alertManager.RaiseAlert(
                        new AlertDefinition
                        {
                            AlertId = "NO_DEVICES_CONFIGURED",
                            Title = "No Devices Configured",
                            Severity = SageTIMSIntegration.Core.Models.Alerts.AlertSeverity.Warning,
                            Description = "No fiscal devices are configured in the system"
                        }, null);
                }

                _logger.LogInformation("Configuration validation completed");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error validating configuration");
                await _alertManager.RaiseAlert(
                    new AlertDefinition
                    {
                        AlertId = "CONFIG_VALIDATION_ERROR",
                        Title = "Configuration Validation Error",
                        Severity = SageTIMSIntegration.Core.Models.Alerts.AlertSeverity.Warning,
                        Description = "Error validating system configuration"
                    }, ex);
            }
        }
    }
}