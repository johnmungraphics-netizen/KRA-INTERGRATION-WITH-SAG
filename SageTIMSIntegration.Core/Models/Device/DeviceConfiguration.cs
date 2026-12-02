using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace SageTIMSIntegration.Core.Models.Device
{
    // Main device configuration model
    public class DeviceConfiguration
    {
        public int Id { get; set; }
        public string IPAddress { get; set; }
        public int Port { get; set; }
        public string Password { get; set; }
        public string SerialNumber { get; set; }
        public List<LocationMapping> Locations { get; set; } = new List<LocationMapping>();
        public Dictionary<string, string> Parameters { get; set; } = new Dictionary<string, string>();
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;


    }

    // Updated location mapping model with additional properties
    public class LocationMapping
    {
        public int Id { get; set; }
        public int DeviceId { get; set; }
        public string LocationId { get; set; }
        public string Name { get; set; }
        public bool IsDefault { get; set; }
        public string FilterCondition { get; set; }
        public string Value { get; set; } // Maintaining compatibility with original model
        public bool IsActive { get; set; } = true; // Add this property

    }

    // System settings model - unchanged
    public class SystemSettings
    {
        public DateTime MinimumFiscalizeDate { get; set; }
        public int MonitoringIntervalSeconds { get; set; }
        public int MaintenanceInterval { get; set; }
        public string BlockFiscalizingTotalNotMatching { get; set; }

        [Required(ErrorMessage = "QR code base path must be specified")]
        public string QRCodeBasePath { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Polling interval must be at least 1 second")]
        public int PollingIntervalSeconds { get; set; } = 60; // Default 1 minute

        [Range(1, int.MaxValue, ErrorMessage = "Batch size must be at least 1")]
        public int BatchSize { get; set; } = 100; // Default batch size

        [Range(1, int.MaxValue, ErrorMessage = "Max retries must be at least 1")]
        public int MaxRetries { get; set; } = 3; // Default 3 retries

        public Dictionary<string, string> DeviceDefaults { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Queue warning threshold must be greater than 0")]
        public int QueueWarningThreshold { get; set; } = 1000; // Default threshold

        [Range(0.1, double.MaxValue, ErrorMessage = "Processing time threshold must be greater than 0")]
        public double ProcessingTimeThreshold { get; set; } = 5.0; // Default 5 seconds

        [Range(1, int.MaxValue, ErrorMessage = "Transaction retention days must be at least 1")]
        public int TransactionRetentionDays { get; set; } = 30; // Default 30 days

        public int RetryFailedTransactionsHours { get; set; }

        [Range(0.001, 0.999, ErrorMessage = "Failure rate threshold must be between 0 and 1")]
        public double FailureRateThreshold { get; set; } = 0.1; // Default 10% failure rate

        public string IgnoreSAPDocTotalUseTotalLineTotal { get; set; }
        public int DeviceMonitoringInterval { get; set; }
        public int DeviceFailureThreshold { get; set; }
        public int PendingTransactionWarningThreshold { get; set; }
        public int QRCodeRetentionDays { get; set; }
        public int DatabaseSizeWarningThreshold { get; set; }
        public bool SimulateErrors { get; set; }
        public int SimulatedDelayMs { get; set; }
        public double ErrorProbability { get; set; }

        public SystemSettings()
        {
            DeviceDefaults = new Dictionary<string, string>();
        }
    }
}