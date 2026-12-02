using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Core.Models.Alerts
{
    public class AlertDefinition
    {
        public string AlertId { get; set; }
        public string Title { get; set; }
        public string CreatedAt { get; set; }
        public AlertSeverity Severity { get; set; }
        public string Description { get; set; }
        public bool RequiresAcknowledgment { get; set; }
        public bool Acknowledged { get; set; }
        public Dictionary<string, object> Context { get; set; }
    }
}
