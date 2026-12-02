using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Core.Models.Transaction
{
    public enum TransactionStatus
    {
        Pending,
        Processing,
        Completed,
        Failed
    }
}
