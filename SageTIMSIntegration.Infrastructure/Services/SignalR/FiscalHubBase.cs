using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Alerts;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Infrastructure.Services.SignalR
{
    public abstract class FiscalHubBase : IFiscalHub, IHubService, ISignalRHub
    {
        protected readonly ILogger _logger;

        protected FiscalHubBase(ILogger logger)
        {
            _logger = logger;
        }

        // IHubService methods
        public abstract Task Start();
        public abstract Task Stop();

        // Common methods
        public abstract Task UpdateTransactionStatus(TransactionStatusUpdate statusUpdate);
        public abstract Task UpdateDeviceStatus(string deviceId, DeviceStatus status);
        public abstract Task NotifyAlert(AlertNotification alert);
        public abstract Task BroadcastQueueStatistics(QueueStatistics statistics);
        public abstract Task BroadcastSystemInfo(SystemHealthInfo healthInfo);
    }
}