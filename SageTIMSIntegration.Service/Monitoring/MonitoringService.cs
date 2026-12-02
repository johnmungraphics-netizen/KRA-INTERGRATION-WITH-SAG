using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Device;
using Microsoft.AspNetCore.SignalR.Client;
using SageTIMSIntegration.Core.Models.Transaction;
using SageTIMSIntegration.Core.Models.Alerts;
//using SageTIMSIntegration.Core.Models.Monitoring;

namespace SageTIMSIntegration.Service.Monitoring
{
    public class MonitoringService : BackgroundService
    {
        private readonly ILogger<MonitoringService> _logger;
        private readonly IDeviceManager _deviceManager;
        private readonly IQueueManager _queueManager;
        private readonly HubConnection _hubConnection;
        private readonly SystemSettings _settings;
        private readonly string _hubUrl;
        private readonly int _maxRetryAttempts;
        private readonly int _retryIntervalSeconds;

        public MonitoringService(
            ILogger<MonitoringService> logger,
            IDeviceManager deviceManager,
            IQueueManager queueManager,
            SystemSettings settings,
            IConfiguration configuration)
        {
            _logger = logger;
            _deviceManager = deviceManager;
            _queueManager = queueManager;
            _settings = settings;
            _hubUrl = configuration["SignalR:HubUrl"];
            _maxRetryAttempts = configuration.GetValue<int>("SignalR:MaxRetryAttempts", 10);
            _retryIntervalSeconds = configuration.GetValue<int>("SignalR:RetryIntervalSeconds", 5);

            _hubConnection = new HubConnectionBuilder()
                .WithUrl(_hubUrl)
                .WithAutomaticReconnect(new[] {
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(5),
                TimeSpan.FromSeconds(10),
                TimeSpan.FromSeconds(30)
            })
                .Build();
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                //    if (_hubConnection.State != HubConnectionState.Connected)
                //    {
                //        await ConnectWithRetry(stoppingToken);
                //    }

                //    await MonitorDevices(stoppingToken);
                //    await MonitorQueue(stoppingToken);
                   await Task.Delay(_settings.MonitoringIntervalSeconds * 1000, stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in monitoring service. Retrying in {Seconds} seconds", _retryIntervalSeconds);
                    await Task.Delay(_retryIntervalSeconds * 1000, stoppingToken);
                }
            }
        }

        private async Task ConnectWithRetry(CancellationToken stoppingToken)
        {
            for (int i = 0; i < _maxRetryAttempts; i++)
            {
                try
                {
                    await _hubConnection.StartAsync(stoppingToken);
                    _logger.LogInformation("Successfully connected to SignalR hub");
                    return;
                }
                catch (Exception ex)
                {
                    if (i == _maxRetryAttempts - 1)
                        throw;

                    _logger.LogWarning(ex, "Failed to connect to SignalR hub. Attempt {Attempt} of {MaxAttempts}. Retrying in {Seconds} seconds",
                        i + 1, _maxRetryAttempts, _retryIntervalSeconds);
                    await Task.Delay(_retryIntervalSeconds * 1000, stoppingToken);
                }
            }
        }


        private async Task MonitorDevices(CancellationToken cancellationToken)
        {
            try
            {
                var devices = await _deviceManager.GetAllDevices();

                foreach (var device in devices)
                {
                    if (cancellationToken.IsCancellationRequested) return;

                    var connection = await _deviceManager.GetDevice(device.SerialNumber);
                    if (connection == null) continue;

                    var status = await _deviceManager.GetStatus(device.SerialNumber);

                    var monitorStatus = new DeviceMonitorStatus
                    {
                        SerialNumber = device.SerialNumber,
                        IPAddress = device.IPAddress,
                        IsOnline = status.IsOnline,
                        PendingTransactions = status.PendingTransactionCount,
                        LastEODDate = status.LastEODDate,
                        LastInvoiceNumber = status.LastInvoiceNumber,
                        IsFiscalized = status.IsFiscalized
                    };

                    await _hubConnection.InvokeAsync("UpdateDeviceStatus",
                        device.SerialNumber,
                        monitorStatus,
                        cancellationToken);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error monitoring devices");
            }
        }

        private async Task MonitorQueue(CancellationToken cancellationToken)
        {
            try
            {
                var stats = await _queueManager.GetStatistics();
                if (cancellationToken.IsCancellationRequested) return;

                // Monitor processing times
                foreach (var kvp in stats.AverageProcessingTimes)
                {
                    if (kvp.Value > _settings.ProcessingTimeThreshold)
                    {
                        var alert = new MonitoringAlert
                        {
                            AlertId = "SLOW_PROCESSING",
                            Title = "Slow Transaction Processing",
                            Severity = AlertSeverity.Warning,
                            Description = $"Average processing time for {kvp.Key} transactions is {kvp.Value:F2} seconds",
                            Timestamp = DateTime.UtcNow,
                            Data = new Dictionary<string, object>
                            {
                                ["ProcessingTime"] = kvp.Value,
                                ["TransactionType"] = kvp.Key,
                                ["Threshold"] = _settings.ProcessingTimeThreshold
                            }
                        };

                        await _hubConnection.InvokeAsync("NotifyAlert", alert, cancellationToken);
                    }
                }

                // Monitor queue size
                var pendingCount = stats.StatusCounts.GetValueOrDefault(TransactionStatus.Pending);
                if (pendingCount > _settings.QueueWarningThreshold)
                {
                    var alert = new MonitoringAlert
                    {
                        AlertId = "QUEUE_SIZE",
                        Title = "Large Queue Size",
                        Severity = AlertSeverity.Warning,
                        Description = $"Queue contains {pendingCount} pending transactions",
                        Timestamp = DateTime.UtcNow,
                        Data = new Dictionary<string, object>
                        {
                            ["PendingCount"] = pendingCount,
                            ["Threshold"] = _settings.QueueWarningThreshold,
                            ["QueueStats"] = stats
                        }
                    };

                    await _hubConnection.InvokeAsync("NotifyAlert", alert, cancellationToken);
                }

                await _queueManager.ValidateQueueHealth();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error monitoring queue");
            }
        }
    } }

    public class DeviceMonitorStatus
    {
        public string SerialNumber { get; set; }
        public string IPAddress { get; set; }
        public bool IsOnline { get; set; }
        public int PendingTransactions { get; set; }
        public DateTime LastEODDate { get; set; }
        public string LastInvoiceNumber { get; set; }
        public bool IsFiscalized { get; set; }
    }

    public class MonitoringAlert
    {
        public string AlertId { get; set; }
        public string Title { get; set; }
        public AlertSeverity Severity { get; set; }
        public string Description { get; set; }
        public DateTime Timestamp { get; set; }
        public Dictionary<string, object> Data { get; set; }
    }

    
