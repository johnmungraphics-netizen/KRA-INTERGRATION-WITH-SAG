using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Models.Transaction;
using SageTIMSIntegration.Core.Models.ErrorHandling;
using System.Linq;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Infrastructure.Data.SQLServer;

namespace SageTIMSIntegration.Infrastructure.Services.ServicesManager
{
    public class ValidationService
    {
        private readonly ILogger<ValidationService> _logger;
        private readonly SystemSettings _settings;
        private readonly DatabaseContext _databaseContext;

        public ValidationService(
            ILogger<ValidationService> logger,
            SystemSettings settings,
            DatabaseContext databaseContext)
        {
            _logger = logger;
            _settings = settings;
            _databaseContext = databaseContext;
        }

        public async Task ValidateTransaction(QueuedTransaction transaction)
        {
            try
            {
                var invoice = transaction.Data;

                // Base validation for all documents
                await ValidateDocument(invoice);

                // Specific validation based on document type
                if (transaction.DocumentType == DocumentType.CreditNote)
                {
                    await ValidateCreditNote(invoice);
                }

                _logger.LogInformation(
                    "Validation passed for transaction {TransactionId}",
                    transaction.DocumentId);
            }
            catch (ValidationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Unexpected error validating transaction {TransactionId}",
                    transaction.DocumentId);
                throw;
            }
        }

        // New method to validate only the document basics (without credit note specific validation)
        public async Task ValidateDocumentOnly(QueuedTransaction transaction)
        {
            try
            {
                var invoice = transaction.Data;

                // Base validation for all documents - no credit note specific validation
                await ValidateDocument(invoice);

                _logger.LogInformation(
                    "Basic document validation passed for transaction {TransactionId}",
                    transaction.DocumentId);
            }
            catch (ValidationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Unexpected error validating document {TransactionId}",
                    transaction.DocumentId);
                throw;
            }
        }

        private async Task ValidateDocument(InvoiceData document)
        {
            // Customer PIN validation only if the PIN is there
            if (!string.IsNullOrEmpty(document.CustomerPIN) &&
                document.CustomerPIN.Length < 11)
            {
                throw new ValidationException("Invalid customer PIN number");
            }

            // Line items validation
            if (document.Lines == null || !document.Lines.Any())
            {
                throw new ValidationException("Document must have at least one line");
            }

            // VAT and HSCode validation
            foreach (var line in document.Lines)
            {
                // Amount validation
                if (line.LineAmount < 1)
                {
                    throw new ValidationException(
                        $"Line amount must be greater than 1 for item {line.ItemCode}");
                }

                // VAT rate validation
                if (line.VATRate != 16 && string.IsNullOrEmpty(line.HSCode))
                {
                    throw new ValidationException(
                        $"HSCode required for item {line.ItemCode} with VAT rate {line.VATRate}%");
                }

                if (line.VATRate == 16 && !string.IsNullOrEmpty(line.HSCode))
                {
                    throw new ValidationException(
                        $"HSCode not allowed for item {line.ItemCode} with standard VAT rate (16%)");
                }
                line.HSCode = !string.IsNullOrEmpty(document.CustomerHSCode)? document.CustomerHSCode:line.HSCode;
                // HSCode format validation
                if (!string.IsNullOrEmpty(line.HSCode))
                {
                    ValidateHSCode(line.HSCode, line.ItemCode);
                }
            }

            // Total amounts validation
            bool.TryParse(_settings.IgnoreSAPDocTotalUseTotalLineTotal, out bool ignoreDocTotal);
            if (!ignoreDocTotal)
            {
                ValidateTotals(document);
            }
        }

        private async Task ValidateCreditNote(InvoiceData creditNote)
        {
            _logger.LogInformation("Validating credit note {Id} with BaseInvoiceNumber={BaseInvoiceNumber}, iLinkedDocID={iLinkedDocID}",
                creditNote.Id,
                creditNote.DeliveryNote,
                creditNote.iLinkedDocID);

            // Use the consolidated validation procedure
            var validationResult = await _databaseContext.ValidateCreditNote(creditNote.Id);

            _logger.LogInformation("Credit note validation result: IsValid={IsValid}, Message={Message}, DeviceNo={DeviceNo}",
                validationResult.IsValid,
                validationResult.Message,
                validationResult.DeviceNo);

            // Use the validation result to determine if we should continue
            if (!validationResult.IsValid)
            {
                throw new ValidationException(validationResult.Message);
            }

            // Additional local validation for credit note amounts
            // Check for negative quantities on credit note lines
            if (creditNote.Lines.Any(l => l.Quantity > 0))
            {
                throw new ValidationException("Credit note line quantities must be negative");
            }
        }

        private void ValidateHSCode(string hsCode, string itemCode)
        {
            // HS Code format validation (XXXX.XX.XX)
            if (!System.Text.RegularExpressions.Regex.IsMatch(
                hsCode, @"^\d{4}\.\d{2}\.\d{2}$"))
            {
                throw new ValidationException(
                    $"Invalid HS Code format for item {itemCode}. Expected format: XXXX.XX.XX");
            }
        }

        private void ValidateTotals(InvoiceData document)
        {
            var calculatedTotal = document.Lines.Sum(l => l.LineAmount);
            var tolerance = 0.01m; // 1 cent tolerance for rounding differences

            if (Math.Abs(calculatedTotal - document.TotalAmount) > tolerance)
            {
                bool.TryParse(_settings.BlockFiscalizingTotalNotMatching, out bool blockFiscalization);

                var message = $"Document total ({document.TotalAmount:N2}) " +
                            $"does not match sum of line amounts ({calculatedTotal:N2})";

                if (blockFiscalization)
                {
                    throw new ValidationException(message);
                }
                else
                {
                    _logger.LogWarning("Total mismatch on document {DocumentId}: {Message}",
                        document.Id, message);
                }
            }
        }
    }

    public class ValidationException : Exception
    {
        public ValidationException(string message) : base(message)
        {
        }

        public object Errors { get; set; }
    }
}