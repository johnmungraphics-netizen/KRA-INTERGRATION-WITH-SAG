using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Interfaces;

namespace SageTIMSIntegration.Service.HealthChecks
{
    public class DeviceHealthCheck : IHealthCheck
    {
        private readonly IDeviceMonitor _monitor;
        private readonly ILogger<DeviceHealthCheck> _logger;

        public DeviceHealthCheck(
            IDeviceMonitor monitor,
            ILogger<DeviceHealthCheck> logger)
        {
            _monitor = monitor;
            _logger = logger;
        }

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var report = await _monitor.GetHealthReport();

                var unresponsiveDevices = report.DeviceStatuses
                    .Where(d => !d.Value.IsResponding)
                    .ToList();

                if (unresponsiveDevices.Any())
                {
                    var data = new Dictionary<string, object>
                    {
                        ["UnresponsiveDevices"] = unresponsiveDevices
                            .Select(d => d.Key)
                            .ToList(),
                        ["TotalDevices"] = report.DeviceStatuses.Count,
                        ["LastChecked"] = report.Timestamp
                    };

                    return HealthCheckResult.Degraded(
                        $"{unresponsiveDevices.Count} devices are unresponsive",
                        data: data);
                }

                return HealthCheckResult.Healthy("All devices are responding");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Device health check failed");
                return HealthCheckResult.Unhealthy("Failed to check device health", ex);
            }
        }
    }
}