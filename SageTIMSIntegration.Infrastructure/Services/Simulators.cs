using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;
using System;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Infrastructure.Services.Simulators
{
    /// <summary>
    /// Inline simulator for Tremol device that can be called directly from the TransactionProcessor
    /// </summary>
    public class TremolSimulator
    {
        private readonly ILogger<TremolSimulator> _logger;
        private readonly Random _random = new Random();
        private readonly bool _simulateErrors;
        private readonly double _errorProbability;

        public TremolSimulator(
            ILogger<TremolSimulator> logger,
            bool simulateErrors = false,
            double errorProbability = 0.05)
        {
            _logger = logger;
            _simulateErrors = simulateErrors;
            _errorProbability = errorProbability;
        }

        /// <summary>
        /// Simulates processing an invoice on the Tremol fiscal device
        /// </summary>
        public async Task<FiscalResult> SimulateProcessInvoice(InvoiceData invoiceData, string deviceId)
        {
            _logger.LogInformation("[SIMULATOR] Processing invoice {InvoiceNumber} on simulated device {DeviceId}",
                invoiceData.InvoiceNumber, deviceId);

            // Simulate processing delay (can adjust as needed)
            await Task.Delay(500);

            // Randomly simulate errors if configured
            if (_simulateErrors && ShouldSimulateError())
            {
                _logger.LogWarning("[SIMULATOR] Error processing invoice {InvoiceNumber}", invoiceData.InvoiceNumber);
                return new FiscalResult
                {
                    Success = false,
                    ErrorCode = "E401",
                    ErrorMessage = "Simulated error processing invoice",
                    DeviceSerial = $"SIM-{deviceId}-{DateTime.Now:yyyyMMdd}"
                };
            }

            // For successful result
            string cuid = GenerateSimulatedCUID();
            string qrCodeData = GenerateQRData(invoiceData, deviceId, cuid);

            _logger.LogInformation("[SIMULATOR] Successfully processed invoice {InvoiceNumber} with CUID {CUID}",
                invoiceData.InvoiceNumber, cuid);

            return new FiscalResult
            {
                Success = true,
                CUIN = cuid,
                QRCodeData = qrCodeData,
                DeviceSerial = $"SIM-{deviceId}-{DateTime.Now:yyyyMMdd}",
                FiscalDateTime = DateTime.Now,
                TotalAmount = (int)(invoiceData.TotalAmount * 100), // Convert to cents
                VATAmount = (int)(invoiceData.TotalTax * 100),      // Convert to cents
            };
        }

        /// <summary>
        /// Simulates processing a credit note on the Tremol fiscal device
        /// </summary>
        public async Task<FiscalResult> SimulateProcessCreditNote(InvoiceData creditNoteData, string deviceId, string baseCuid)
        {
            _logger.LogInformation("[SIMULATOR] Processing credit note {InvoiceNumber} for base invoice {BaseCUID} on simulated device {DeviceId}",
                creditNoteData.InvoiceNumber, baseCuid, deviceId);

            // Simulate processing delay (slightly longer for credit notes)
            await Task.Delay(800);

            // Randomly simulate errors if configured
            if (_simulateErrors && ShouldSimulateError())
            {
                _logger.LogWarning("[SIMULATOR] Error processing credit note {InvoiceNumber}", creditNoteData.InvoiceNumber);
                return new FiscalResult
                {
                    Success = false,
                    ErrorCode = "E402",
                    ErrorMessage = "Simulated error processing credit note",
                    DeviceSerial = $"SIM-{deviceId}-{DateTime.Now:yyyyMMdd}"
                };
            }

            // For successful result
            string cuid = GenerateSimulatedCUID();
            string qrCodeData = GenerateQRData(creditNoteData, deviceId, cuid, true, baseCuid);

            _logger.LogInformation("[SIMULATOR] Successfully processed credit note {InvoiceNumber} with CUID {CUID}",
                creditNoteData.InvoiceNumber, cuid);

            return new FiscalResult
            {
                Success = true,
                CUIN = cuid,
                QRCodeData = qrCodeData,
                DeviceSerial = $"SIM-{deviceId}-{DateTime.Now:yyyyMMdd}",
                FiscalDateTime = DateTime.Now,
                
            };
        }

        #region Helper Methods

        private bool ShouldSimulateError()
        {
            return _random.NextDouble() < _errorProbability;
        }

        private string GenerateSimulatedCUID()
        {
            return $"KRA{DateTime.Now:yyMMdd}{_random.Next(100000, 999999)}";
        }

        private string GenerateQRData(InvoiceData invoiceData, string deviceId, string cuid, bool isCreditNote = false, string baseCuid = null)
        {
            string timestamp = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            string invoiceType = isCreditNote ? "CN" : "INV";
            string customerPin = invoiceData.CustomerPIN ?? "A000000000X";

            decimal totalExcl = invoiceData.TotalExcl;
            decimal totalVat = invoiceData.TotalTax;
            decimal totalIncl = invoiceData.TotalIncl;

            // For credit notes, make the amounts negative
            if (isCreditNote)
            {
                totalExcl = -totalExcl;
                totalVat = -totalVat;
                totalIncl = -totalIncl;
            }

            string serialNumber = $"SIM-{deviceId}-{DateTime.Now:yyyyMMdd}";
            string qrData = $"{{\"cuid\":\"{cuid}\",\"inv\":\"{invoiceData.InvoiceNumber}\",\"dt\":\"{timestamp}\",\"tp\":\"{invoiceType}\",\"pin\":\"{customerPin}\",\"ttl\":{totalIncl:0.00},\"vat\":{totalVat:0.00},\"taxable\":{totalExcl:0.00},\"device\":\"{serialNumber}\"";

            // Add reference to base invoice for credit notes
            if (isCreditNote && !string.IsNullOrEmpty(baseCuid))
            {
                qrData += $",\"ref\":\"{baseCuid}\"";
            }

            qrData += "}";

            return qrData;
        }

        #endregion
    }
}