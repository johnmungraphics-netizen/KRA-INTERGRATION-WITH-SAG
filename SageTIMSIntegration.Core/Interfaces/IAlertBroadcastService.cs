using SageTIMSIntegration.Core.Models.Alerts;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Core.Interfaces
{
    public interface IAlertBroadcastService
    {
        Task BroadcastAlert(AlertMessage alert, string[] targetGroups);
        Task BroadcastNotification(AlertNotification notification, string[] targetGroups);
    }
}
