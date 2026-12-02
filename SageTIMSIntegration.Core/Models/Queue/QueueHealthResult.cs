// Core/Models/Queue/QueueHealthResult.cs
using SageTIMSIntegration.Core.Interfaces;

namespace SageTIMSIntegration.Core.Models.Queue
{
    public class QueueHealthResult
    {
        public QueueStatistics Statistics { get; set; }
        public bool IsHealthy { get; set; }
        public string[] Warnings { get; set; }
        public string[] Errors { get; set; }
    }
}