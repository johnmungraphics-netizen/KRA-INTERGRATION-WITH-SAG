using System;
using System.Collections.Generic;
using System.Linq;
using SageTIMSIntegration.Core.Models.Transaction;

namespace SageTIMSIntegration.Infrastructure.Mappers
{
    public static class QueueMapper
    {
        public static Core.Models.Transaction.QueuedTransaction ToInterface(Data.SQLite.QueuedTransaction transaction)
        {
            if (transaction == null) return null;

            return new Core.Models.Transaction.QueuedTransaction
            {
                Id = transaction.Id,
                DocumentId = transaction.DocumentId,
                DocumentType = MapToInterfaceDocumentType(transaction.DocumentType),
                DocumentNumber = transaction.DocumentNumber,
                Location = transaction.DeviceId,
                Status = MapToInterfaceStatus(transaction.Status),
                ErrorMessage = transaction.ErrorMessage,
                ProcessingAttempt = transaction.RetryCount,
                Data = transaction.Data,
                CreatedAt = transaction.CreatedAt,
                UpdatedAt = transaction.UpdatedAt
            };
        }

        public static Data.SQLite.QueuedTransaction ToRepository(Core.Models.Transaction.QueuedTransaction transaction)
        {
            if (transaction == null) return null;

            return new Data.SQLite.QueuedTransaction
            {
                Id = transaction.Id,
                DocumentId = transaction.DocumentId,
                DocumentType = MapToRepositoryDocumentType(transaction.DocumentType),
                DocumentNumber = transaction.DocumentNumber,
                DeviceId = transaction.Location,
                Status = MapToRepositoryStatus(transaction.Status),
                ErrorMessage = transaction.ErrorMessage,
                RetryCount = transaction.ProcessingAttempt,
                Data = transaction.Data,
                CreatedAt = transaction.CreatedAt,
                UpdatedAt = transaction.UpdatedAt
            };
        }

        public static Core.Interfaces.QueueStatistics ToInterface(Data.SQLite.QueueStatistics stats)
        {
            if (stats == null) return null;

            return new Core.Interfaces.QueueStatistics
            {
                StatusCounts = stats.StatusCounts.ToDictionary(
                    kvp => MapToInterfaceStatus(kvp.Key),
                    kvp => kvp.Value
                ),
                AverageProcessingTimes = stats.AverageProcessingTimes.ToDictionary(
                    kvp => MapToInterfaceStatus(kvp.Key),
                    kvp => kvp.Value
                ),
                TotalPending = stats.TotalPending,
                TotalProcessed = stats.TotalProcessed,
                TotalFailed = stats.TotalFailed,
                AverageQueueTime = stats.AverageQueueTime,
                FailuresByDevice = stats.FailuresByDevice
            };
        }

        private static Core.Interfaces.DocumentType MapToInterfaceDocumentType(Data.SQLite.DocumentType documentType)
        {
            return documentType switch
            {
                Data.SQLite.DocumentType.Invoice => Core.Interfaces.DocumentType.Invoice,
                Data.SQLite.DocumentType.CreditNote => Core.Interfaces.DocumentType.CreditNote,
                _ => Core.Interfaces.DocumentType.Invoice // Default fallback
            };
        }

        private static Data.SQLite.DocumentType MapToRepositoryDocumentType(Core.Interfaces.DocumentType documentType)
        {
            return documentType switch
            {
                Core.Interfaces.DocumentType.Invoice => Data.SQLite.DocumentType.Invoice,
                Core.Interfaces.DocumentType.CreditNote => Data.SQLite.DocumentType.CreditNote,
                _ => Data.SQLite.DocumentType.Invoice // Default fallback
            };
        }

        private static Core.Models.Transaction.TransactionStatus MapToInterfaceStatus(Data.SQLite.TransactionStatus status)
        {
            return status switch
            {
                Data.SQLite.TransactionStatus.Pending => Core.Models.Transaction.TransactionStatus.Pending,
                Data.SQLite.TransactionStatus.Processing => Core.Models.Transaction.TransactionStatus.Processing,
                Data.SQLite.TransactionStatus.Completed => Core.Models.Transaction.TransactionStatus.Completed,
                Data.SQLite.TransactionStatus.Failed => Core.Models.Transaction.TransactionStatus.Failed,
                _ => Core.Models.Transaction.TransactionStatus.Pending // Default fallback
            };
        }

        private static Data.SQLite.TransactionStatus MapToRepositoryStatus(Core.Models.Transaction.TransactionStatus status)
        {
            return status switch
            {
                Core.Models.Transaction.TransactionStatus.Pending => Data.SQLite.TransactionStatus.Pending,
                Core.Models.Transaction.TransactionStatus.Processing => Data.SQLite.TransactionStatus.Processing,
                Core.Models.Transaction.TransactionStatus.Completed => Data.SQLite.TransactionStatus.Completed,
                Core.Models.Transaction.TransactionStatus.Failed => Data.SQLite.TransactionStatus.Failed,
                _ => Data.SQLite.TransactionStatus.Pending // Default fallback
            };
        }
    }
}