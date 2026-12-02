// In Core project, create ITremolConnection.cs
using SageTIMSIntegration.Core.Models.Transaction;
using System.Threading.Tasks;
using System;
using SageTIMSIntegration.Core.Models.Device;

namespace SageTIMSIntegration.Core.Interfaces
{
    public interface ITremolConnection //: IDisposable
    {
        Task Connect();
        Task<DeviceStatus> GetStatus();
        Task<DeviceDiagnostics> GetDiagnostics();
        Task TestConnection();
        Task<FiscalResult> ProcessInvoice(InvoiceData invoice);
        Task<FiscalResult> ProcessCreditNote(InvoiceData creditNote, string baseInvoiceCUIN);

    }
}