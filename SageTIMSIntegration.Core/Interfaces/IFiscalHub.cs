using SageTIMSIntegration.Core.Models.Alerts;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Core.Interfaces
{
    public interface IFiscalHub : IHubService
    {
        Task UpdateTransactionStatus(TransactionStatusUpdate statusUpdate);
        Task UpdateDeviceStatus(string deviceId, DeviceStatus status);
        Task NotifyAlert(AlertNotification alert);
        Task BroadcastQueueStatistics(QueueStatistics statistics);
        Task BroadcastSystemInfo(SystemHealthInfo healthInfo);
    }

    public class SystemHealthInfo
    {
        public string Status { get; set; }
        public System.DateTime Timestamp { get; set; }
        public Dictionary<string, string> Metrics { get; set; }
        public List<string> ActiveDevices { get; set; }
        public int PendingTransactions { get; set; }
        public long DatabaseSize { get; set; }
    }
}