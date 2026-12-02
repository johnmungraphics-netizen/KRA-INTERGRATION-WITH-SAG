// Core/Interfaces/IFiscalClient.cs
using System;
using System.Threading.Tasks;
using System.Collections.Generic;
using SageTIMSIntegration.Core.Models.Alerts;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;

namespace SageTIMSIntegration.Core.Interfaces
{
    public interface IFiscalClient
    {
        Task ReceiveDeviceStatus(DeviceStatus status);
        Task ReceiveTransactionUpdate(TransactionStatusUpdate statusUpdate);
        Task ReceiveAlert(AlertMessage alert);
    }

   
}

