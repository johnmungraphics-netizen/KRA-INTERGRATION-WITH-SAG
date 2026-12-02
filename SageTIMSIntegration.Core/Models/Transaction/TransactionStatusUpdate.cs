using System;
using System.Collections.Generic;

namespace SageTIMSIntegration.Core.Models.Transaction
{
    public class TransactionStatusUpdate
    {
        public int DocumentId { get; set; }
        public TransactionStatus Status { get; set; }
        public DateTime Timestamp { get; set; }
        public string DeviceId { get; set; }
        public string ErrorMessage { get; set; }
        public int? ProcessingAttempt { get; set; }
        public Dictionary<string, object> AdditionalData { get; set; } = new Dictionary<string, object>();

        // Helper methods for AdditionalData
        public void SetMessage(string message)
        {
            AdditionalData["Message"] = message;
        }

        public void SetQRCodeUrl(string url)
        {
            AdditionalData["QRCodeUrl"] = url;
        }

        public void SetCUIN(string cuin)
        {
            AdditionalData["CUIN"] = cuin;
        }

        public void SetProcessingTime(long processingTime)
        {
            AdditionalData["ProcessingTime"] = processingTime;
        }
    }
}