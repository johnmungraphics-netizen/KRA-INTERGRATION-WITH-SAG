// Core/Models/Alerts/AlertMessage.cs
namespace SageTIMSIntegration.Core.Models.Alerts
{
    public class AlertMessage
    {
        public string AlertId { get; set; }
        public string Title { get; set; }
        public AlertSeverity Severity { get; set; }
        public string Description { get; set; }
        public DateTime Timestamp { get; set; }
        public object Context { get; set; }
    }
}