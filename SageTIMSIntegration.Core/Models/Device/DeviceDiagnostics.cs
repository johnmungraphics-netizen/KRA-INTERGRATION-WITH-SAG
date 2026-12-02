using SageTIMSIntegration.Core.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Core.Models.Device
{
    public class DeviceDiagnostics
    {
        public string DeviceSerial { get; set; }
        public string LastInvoiceCUNum { get; set; }


        public string LastInvoiceDate { get; set; }
        public string LastEODDate { get; set; }
        public int InvoicesSent { get; set; }
        public string SDIdxPos { get; set; }
        public DeviceType DeviceType { get; set; }
        public string LastInvoiceNumber { get; set; }
        public bool IsOnline { get; set; }
        public bool IsFiscalized { get; set; }
        public bool HasPendingTransactions { get; set; }
        public string Location { get; set; }
    }
}
