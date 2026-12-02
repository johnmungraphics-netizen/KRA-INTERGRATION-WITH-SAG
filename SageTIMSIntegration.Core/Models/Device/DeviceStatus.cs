// Core/Models/Device/DeviceStatus.cs
namespace SageTIMSIntegration.Core.Models.Device
{
    

    public class DeviceStatus
    {
        public bool IsOnline { get; set; }
        public bool IsFiscalized { get; set; }
        public string serialNumber { get; set; }
        public bool HasPendingTransactions { get; set; }
        public string LastInvoiceNumber { get; set; }
        public DateTime LastEODDate { get; set; }
        public int PendingTransactionCount { get; set; }
        public Dictionary<string, string> Metrics { get; set; }
        public string DeviceIP { get; set; }
        public object PendingCount { get; set; }
    }
}

