using Microsoft.AspNetCore.Mvc;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Alerts;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Queue;
using SageTIMSIntegration.Infrastructure.Data.SQLite;
using SageTIMSIntegration.Infrastructure.Services.DeviceCommunication;
using SageTIMSIntegration.Infrastructure.Services.ServicesManager;
using AlertSeverity = SageTIMSIntegration.Core.Models.Alerts.AlertSeverity;
using QueueStatistics = SageTIMSIntegration.Core.Interfaces.QueueStatistics;
//using QueueStatistics = SageTIMSIntegration.Core.Models.Queue.QueueStatistics;

namespace SageTIMSIntegration.API.Controllers
{
    [ApiController]
    [Route("api/v1/[controller]")]
    public class MonitoringController : ControllerBase
    {
        private readonly ILogger<MonitoringController> _logger;
        private readonly IDeviceMonitor _deviceMonitor;
        private readonly IQueueManager _queueManager;
        private readonly IAlertManager _alertManager;

        public MonitoringController(
            ILogger<MonitoringController> logger,
            IDeviceMonitor deviceMonitor,
            IQueueManager queueManager,
            IAlertManager alertManager)
        {
            _logger = logger;
            _deviceMonitor = deviceMonitor;
            _queueManager = queueManager;
            _alertManager = alertManager;
        }

        [HttpGet("health")]
        public async Task<ActionResult<SystemHealthReport>> GetSystemHealth()
        {
            try
            {
                var deviceHealth = await _deviceMonitor.GetHealthReport();
                var queueStats = await _queueManager.GetStatistics();

                return Ok(new SystemHealthReport
                {
                    Timestamp = DateTime.UtcNow,
                    DeviceHealth = deviceHealth,
                    QueueStatistics = queueStats
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting system health");
                return StatusCode(500, "Error retrieving system health");
            }
        }

        // In MonitoringController.cs
        [HttpGet("alerts")]
        public async Task<ActionResult<AlertsResponse>> GetAlerts(
            [FromQuery] AlertFilter filter)
        {
            try
            {
                var alerts = await _alertManager.GetAlerts(
                    filter.Severity,
                    filter.StartDate,
                    filter.EndDate,
                filter.IncludeAcknowledged);
                

                // Initialize response
                var response = new AlertsResponse
                {
                    Alerts = alerts,
                    TotalCount = alerts?.Count ?? 0,
                    UnacknowledgedCount = alerts?.Count(a => !a.Acknowledged) ?? 0
                };
                

          
                return Ok(response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting alerts");
                return StatusCode(500, "Error retrieving alerts");
            }
        }

       

        [HttpGet("queue/status")]
        public async Task<ActionResult<QueueStatus>> GetQueueStatus()
        {
            try
            {
                var stats = await _queueManager.GetStatistics();
                await _queueManager.ValidateQueueHealth();

                return Ok(new QueueStatus
                {
                    Statistics = stats,
                    LastUpdated = DateTime.UtcNow
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting queue status");
                return StatusCode(500, "Error retrieving queue status");
            }
        }

        [HttpPost("queue/retry-failed")]
        public async Task<ActionResult> RetryFailedTransactions()
        {
            try
            {
                await _queueManager.RetryFailedTransactions();
                return Ok();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrying failed transactions");
                return StatusCode(500, "Error retrying failed transactions");
            }
        }

        [HttpGet("devices/{deviceId}/status")]
        public async Task<ActionResult<DeviceStatus>> GetDeviceStatus(string deviceId)
        {
            try
            {
                var health = await _deviceMonitor.GetHealthReport();

                if (!health.DeviceStatuses.TryGetValue(deviceId, out var status))
                {
                    return NotFound($"Device {deviceId} not found");
                }

                return Ok(status);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting device status for {DeviceId}", deviceId);
                return StatusCode(500, "Error retrieving device status");
            }
        }

        [HttpPost("devices/{deviceId}/test-connection")]
        public async Task<ActionResult> TestDeviceConnection(string deviceId)
        {
            try
            {
                var deviceService = HttpContext.RequestServices
                    .GetRequiredService<DeviceService>();

                await deviceService.TestConnection(deviceId);
                return Ok();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error testing connection for device {DeviceId}", deviceId);
                return StatusCode(500, "Error testing device connection");
            }
        }
        
        // Add this method to the MonitoringController class
        [HttpPost("alerts/{alertId}/acknowledge")]
        public async Task<ActionResult> AcknowledgeAlert(int alertId, [FromBody] AcknowledgeModel model)
        {
            try
            {
                if (string.IsNullOrEmpty(model.AcknowledgedBy))
                {
                    return BadRequest("AcknowledgedBy is required");
                }

                await _alertManager.AcknowledgeAlert(alertId, model.AcknowledgedBy);
                _logger.LogInformation("Alert {AlertId} acknowledged by {User}", alertId, model.AcknowledgedBy);
                return Ok(new { Success = true, Message = "Alert acknowledged successfully" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error acknowledging alert {AlertId}", alertId);
                return StatusCode(500, "Error acknowledging alert");
            }
        }


    }
// Add this class to the namespace or at the bottom of the controller file
    public class AcknowledgeModel
    {
        public string AcknowledgedBy { get; set; }
    }
    public class AlertFilter
    {
        public SageTIMSIntegration.Core.Models.Alerts.AlertSeverity? Severity { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public bool IncludeAcknowledged { get; set; }
    }

    public class AlertsResponse
    {
        public List<AlertDefinition> Alerts { get; set; }
        public int TotalCount { get; set; }
        public int UnacknowledgedCount { get; set; }
    
 
    }

    public class SystemHealthReport
    {
        public DateTime Timestamp { get; set; }
        public DeviceHealthReport DeviceHealth { get; set; }
        public QueueStatistics QueueStatistics { get; set; }
    }

    public class QueueStatus
    {
        public QueueStatistics Statistics { get; set; }
        public QueueHealthResult Health { get; set; }
        public DateTime LastUpdated { get; set; }
    }
}