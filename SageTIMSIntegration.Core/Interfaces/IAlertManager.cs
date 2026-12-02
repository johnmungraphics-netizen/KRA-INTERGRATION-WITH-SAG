using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SageTIMSIntegration.Core.Models.Alerts;

namespace SageTIMSIntegration.Core.Interfaces
{
    public interface IAlertManager
    {
        /// <summary>
        /// Raises a new alert in the system
        /// </summary>
        /// <param name="alert">The alert definition containing alert details</param>
        /// <param name="context">Additional context information for the alert</param>
        Task RaiseAlert(AlertDefinition alert, object context);

        /// <summary>
        /// Retrieves alerts based on filtering criteria
        /// </summary>
        /// <param name="severity">Optional severity filter</param>
        /// <param name="startDate">Optional start date filter</param>
        /// <param name="endDate">Optional end date filter</param>
        /// <param name="IncludeAcknowledged">Optional end date filter</param>
        /// <returns>A list of alerts matching the criteria</returns>
        Task<List<AlertDefinition>> GetAlerts(AlertSeverity? severity, DateTime? startDate, DateTime? endDate,bool includeAcknowledged);
        
        /// <summary>
        /// Acknowledges an alert
        /// </summary>
        /// <param name="alertId">The ID of the alert to acknowledge</param>
        /// <param name="acknowledgedBy">Username of the person acknowledging the alert</param>
        /// <returns>A task representing the asynchronous operation</returns>
        Task AcknowledgeAlert(int alertId, string acknowledgedBy);
    }
}