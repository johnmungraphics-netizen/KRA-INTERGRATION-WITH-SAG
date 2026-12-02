using SageTIMSIntegration.Core.Models.Device;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Core.Interfaces
{
    public interface IDeviceMonitor
    {
        /// <summary>
        /// Gets a health report for all monitored devices
        /// </summary>
        Task<DeviceHealthReport> GetHealthReport();

        /// <summary>
        /// Monitors the specified devices continuously until cancellation is requested
        /// </summary>
        /// <param name="devices">The devices to monitor</param>
        /// <param name="cancellationToken">Token to cancel monitoring</param>
        Task MonitorDevices(IEnumerable<DeviceConfiguration> devices, CancellationToken cancellationToken);

        /// <summary>
        /// Gets the current status of a specific device
        /// </summary>
        /// <param name="deviceId">The ID of the device</param>
        /// <returns>The current device status</returns>
        Task<DeviceStatus> GetStatus(string deviceId);
    }
}
