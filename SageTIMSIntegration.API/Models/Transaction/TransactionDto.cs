using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Transaction;

namespace SageTIMSIntegration.API.Models.Transaction
{
    public class TransactionFilterDto
    {
        public DateTime? StartDate { get; set; }

        public DateTime? EndDate { get; set; }

        public string Status { get; set; }

        public string DeviceId { get; set; }

        public string Location { get; set; }

        public int Page { get; set; } = 1;

        public int PageSize { get; set; } = 50;
    }

    public class RetryRequestDto
    {
        public List<int> TransactionIds { get; set; }

        public DateTime? Since { get; set; }
    }

    public class PagedResultDto<T>
    {
        public List<T> Items { get; set; }

        public int TotalItems { get; set; }

        public int CurrentPage { get; set; }

        public int TotalPages { get; set; }

        public int PageSize { get; set; }
    }

    public class QueuedTransactionDto
    {
        public int Id { get; set; }

        public int DocumentId { get; set; }

        public string DocumentNumber { get; set; }

        public DocumentType DocumentType { get; set; }

        public TransactionStatus Status { get; set; }

        public string DeviceId { get; set; }

        public string Location { get; set; }

        public DateTime CreatedAt { get; set; }

        public DateTime? ProcessedAt { get; set; }

        public int RetryCount { get; set; }

        public string ErrorMessage { get; set; }

        public string QRCodeUrl { get; set; }

        public string CUIN { get; set; }

        public long? ProcessingTime { get; set; }

        public InvoiceDataDto Data { get; set; }
    }

    public class InvoiceDataDto
    {
        public int Id { get; set; }

        public string InvoiceNumber { get; set; }

        public DateTime InvoiceDate { get; set; }

        public decimal TotalAmount { get; set; }

        public decimal VATAmount { get; set; }

        public string Location { get; set; }

        public string CustomerPIN { get; set; }

        public string CustomerName { get; set; }

        public int DocumentType { get; set; }

        public string BaseInvoiceNumber { get; set; }

        public string BaseCUIN { get; set; }

        public List<InvoiceLineDto> Lines { get; set; } = new List<InvoiceLineDto>();
    }

    public class InvoiceLineDto
    {
        public string ItemCode { get; set; }

        public string Description { get; set; }

        public string HSCode { get; set; }

        public decimal Quantity { get; set; }

        public decimal UnitPrice { get; set; }

        public decimal VATRate { get; set; }

        public decimal LineAmount { get; set; }

        public string MeasureUnit { get; set; }

        public decimal DiscountPercentage { get; set; }
    }

    public class QueueStatisticsDto
    {
        public Dictionary<TransactionStatus, int> StatusCounts { get; set; } = new Dictionary<TransactionStatus, int>();

        public Dictionary<TransactionStatus, double> AverageProcessingTimes { get; set; } = new Dictionary<TransactionStatus, double>();

        public int TotalPending { get; set; }

        public int TotalProcessed { get; set; }

        public int TotalFailed { get; set; }

        public double AverageQueueTime { get; set; }

        public Dictionary<string, int> FailuresByDevice { get; set; } = new Dictionary<string, int>();
    }

    public class FiscalResultDto
    {
        public bool Success { get; set; }

        public string CUIN { get; set; }

        public string QRCodePath { get; set; }

        public string DeviceSerial { get; set; }

        public DateTime FiscalDateTime { get; set; }

        public string ErrorCode { get; set; }

        public string ErrorMessage { get; set; }

        public string QRCodeData { get; set; }

        public int DocumentId { get; set; }

        public decimal TotalAmountValue { get; set; }

        public decimal VATAmountValue { get; set; }
    }
}