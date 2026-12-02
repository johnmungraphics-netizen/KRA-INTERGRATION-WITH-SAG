using System;
using System.Collections.Generic;
using SageTIMSIntegration.API.Models.Device;
using SageTIMSIntegration.API.Models.Transaction;
using SageTIMSIntegration.Core.Models.Alerts;
using SageTIMSIntegration.Core.Models.Transaction;

namespace SageTIMSIntegration.API.Models.Monitoring
{
    public class AlertFilterDto
    {
        public AlertSeverity? Severity { get; set; }

        public DateTime? StartDate { get; set; }

        public DateTime? EndDate { get; set; }

        public bool IncludeAcknowledged { get; set; }
    }

    public class AlertResponseDto
    {
        public List<AlertDto> Alerts { get; set; }

        public int TotalCount { get; set; }

        public int UnacknowledgedCount { get; set; }
    }

    public class AlertDto
    {
        public string AlertId { get; set; }

        public string Title { get; set; }

        public string Description { get; set; }

        public AlertSeverity Severity { get; set; }

        public DateTime Timestamp { get; set; }

        public bool Acknowledged { get; set; }

        public string Source { get; set; }

        public Dictionary<string, object> Context { get; set; }
    }

    public class SystemHealthDto
    {
        public string Status { get; set; }

        public DateTime Timestamp { get; set; }

        public DeviceHealthDto DeviceHealth { get; set; }

        public QueueStatisticsDto QueueStatistics { get; set; }

        public Dictionary<string, ComponentHealthDto> Components { get; set; } = new Dictionary<string, ComponentHealthDto>();

        public string Error { get; set; }
    }

    public class ComponentHealthDto
    {
        public string Status { get; set; }

        public Dictionary<string, object> Details { get; set; } = new Dictionary<string, object>();
    }

    public class QueueStatusDto
    {
        public QueueStatisticsDto Statistics { get; set; }

        public QueueHealthDto Health { get; set; }

        public DateTime LastUpdated { get; set; }
    }

    public class QueueHealthDto
    {
        public string Status { get; set; }

        public int PendingCount { get; set; }

        public int FailedCount { get; set; }

        public int AgedPendingCount { get; set; }

        public List<string> Warnings { get; set; } = new List<string>();
    }
}