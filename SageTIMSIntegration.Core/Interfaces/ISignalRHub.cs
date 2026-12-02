using SageTIMSIntegration.Core.Models.Alerts;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Core.Interfaces
{
   
    public interface ISignalRHub
    {

        Task UpdateDeviceStatus(string deviceId, DeviceStatus status);
        Task UpdateTransactionStatus(TransactionStatusUpdate statusUpdate);
        //Task NotifyAlert(AlertMessage alert);
        Task NotifyAlert(AlertNotification alertNotification);

    }
}