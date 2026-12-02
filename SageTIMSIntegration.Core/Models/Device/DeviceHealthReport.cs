// Core/Models/Device/DeviceHealthReport.cs
using SageTIMSIntegration.Core.Interfaces;

namespace SageTIMSIntegration.Core.Models.Device
{
    public class DeviceHealthReport
    {
        public DateTime Timestamp { get; set; }
        public Dictionary<string, DeviceHealthStatus> DeviceStatuses { get; set; }
    }

    public class DeviceHealthStatus
    {
        public bool IsResponding { get; set; }
        public DateTime LastSuccessfulCheck { get; set; }
        public int ConsecutiveFailures { get; set; }
        public DeviceStatus LastKnownStatus { get; set; }
    }
}