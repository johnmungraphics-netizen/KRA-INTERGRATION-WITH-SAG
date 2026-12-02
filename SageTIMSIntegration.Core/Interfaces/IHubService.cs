using SageTIMSIntegration.Core.Models.Device;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Core.Interfaces
{
    public interface IHubService
    {
        Task UpdateDeviceStatus(string deviceId, DeviceStatus status);
        Task Start();
        Task Stop();
    }
}
