using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Core.Models.Alerts
{
    public class AlertNotification
    {
        public string AlertId { get; set; }
        public string Title { get; set; }
        public AlertSeverity Severity { get; set; }
        public string Description { get; set; }
        public DateTime Timestamp { get; set; }
        public object Context { get; set; }
    }
}
