using SageTIMSIntegration.Core.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Core.Models.Transaction
{
    public class QueuedTransaction
    {
        public int Id { get; set; }
        public int DocumentId { get; set; }
        public string DocumentNumber { get; set; }  // Add this missing property
        public DocumentType DocumentType { get; set; }
        public string Location { get; set; }
        public TransactionStatus Status { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public int ProcessingAttempt { get; set; }
        public InvoiceData Data { get; set; }
        public string ErrorMessage { get; set; }
        public int? BaseInvoiceId { get; set; }
        public string LastError { get; set; }
    }
}
