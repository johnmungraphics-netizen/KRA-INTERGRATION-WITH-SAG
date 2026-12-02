using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Core.Interfaces
{
   
    public interface IDeviceBroadcastService
    {
       
            Task BroadcastDeviceStatus(string deviceId, DeviceStatus status);
            Task BroadcastTransactionStatus(TransactionStatusUpdate statusUpdate);
       

    }
}
