using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;
using System.Threading;

namespace SageTIMSIntegration.Infrastructure.Services.TremolDevice
{
    public class TremolConnection : ITremolConnection //--, IDisposable
    {
        private readonly ILogger<TremolConnection> _logger;
        private readonly DeviceConfiguration _config;
        private readonly FP _fp;
        private bool _isConnected;
        private readonly string _location;
        private readonly SemaphoreSlim _deviceLock = new SemaphoreSlim(1, 1);
        private bool _isDisposed;
        private bool _isSimulation;

        public TremolConnection(ILogger<TremolConnection> logger, DeviceConfiguration config, string zfpLabServerAddress)
        {
            _logger = logger;
            _config = config;

            // Get the first active location for this device
            _location = _config.Locations.Find(l => l.IsActive)?.LocationId ?? "Unknown";

            // Initialize FP with the ZFPLabServer address
            _fp = new FP { ServerAddress = zfpLabServerAddress };

            // Determine if we should use simulation mode
            _isSimulation = string.Equals(zfpLabServerAddress, "simulation", StringComparison.OrdinalIgnoreCase);

            // Log configuration for debugging
            _logger.LogInformation($"TremolConnection initialized with ZFPLabServer: {zfpLabServerAddress}");
            _logger.LogInformation($"Device configuration: IP={config.IPAddress}, Port={config.Port}, Serial={config.SerialNumber}, Location={_location}");
        }

        public async Task Connect()
        {
            await _deviceLock.WaitAsync();
            try
            {
                if (_isSimulation)
                {
                    _isConnected = true;
                    _logger.LogInformation($"Connected to simulated device at {_config.IPAddress}:{_config.Port} for location {_location}");
                    return;
                }

                _logger.LogInformation($"Connecting to Tremol device at {_config.IPAddress}:{_config.Port} for location {_location}");

                // Ensure ZFPLabServer address is set correctly
                if (string.IsNullOrEmpty(_fp.ServerAddress))
                {
                    throw new DeviceConnectionException(
                        "ZFPLabServer address is not set. This is required for connecting to Tremol devices.", null);
                }

                // Connect to the device through ZFPLabServer
                _fp.ServerSetDeviceTcpSettings(
                    _config.IPAddress,
                    _config.Port,
                    _config.Password
                );

                // Test the connection by getting device status
                var status = _fp.ReadStatus();
                _isConnected = true;

                _logger.LogInformation($"Successfully connected to device {_config.SerialNumber} for location {_location}");
            }
            catch (Exception ex)
            {
                _isConnected = false;
                _logger.LogError(ex, $"Failed to connect to device {_config.SerialNumber} for location {_location}");
                throw new DeviceConnectionException($"Failed to connect to device: {ex.Message}", ex);
            }
            finally
            {
                _deviceLock.Release();
            }
        }

        public async Task<DeviceDiagnostics> GetDiagnostics()
        {
            //await _deviceLock.WaitAsync();
            try
            {
                if (_isSimulation)
                {
                    return new DeviceDiagnostics
                    {
                        DeviceSerial = _config.SerialNumber,
                        DeviceType = DeviceType.AType,
                        IsOnline = true,
                        LastInvoiceNumber = "SIM000123",
                        LastEODDate = DateTime.Now.ToString("ddMMyy"),
                        IsFiscalized = true,
                        HasPendingTransactions = false,
                        Location = _location,
                        InvoicesSent = 0
                    };
                }

                if (!_isConnected)
                {
                    await Connect();
                }

                var status = _fp.ReadStatus();
                var diagnostics = _fp.ReadDiagnostics();
                var serialNumber = _fp.ReadCUnumbers().SerialNumber;

                return new DeviceDiagnostics
                {
                    DeviceSerial = serialNumber,
                    DeviceType = DeviceType.AType,
                    IsOnline = _isConnected,
                    LastInvoiceNumber = diagnostics.LastInvoiceCUNum,
                    LastEODDate = diagnostics.LastEODDate,
                    IsFiscalized = status.CU_fiscalized,
                    HasPendingTransactions = status.Unsent_receipts,
                    Location = _location,
                    InvoicesSent = int.Parse(diagnostics.InvoicesSent)
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error getting device diagnostics for location {_location}");
                throw new DeviceStatusException("Failed to get device diagnostics", ex);
            }
            finally
            {
                //_deviceLock.Release();
            }
        }

        public async Task TestConnection()
        {
            //await _deviceLock.WaitAsync();
            try
            {
                if (_isSimulation)
                {
                    _logger.LogInformation($"Connection test successful for simulated device {_config.SerialNumber} at location {_location}");
                    return;
                }

                if (!_isConnected)
                {
                    await Connect();
                }

                var status = _fp.ReadStatus();
                if (!status.CU_fiscalized)
                {
                    _logger.LogWarning($"Device {_config.SerialNumber} for location {_location} is not fiscalized");
                }

                _logger.LogInformation($"Connection test successful for device {_config.SerialNumber} at location {_location}");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Connection test failed for device {_config.SerialNumber} at location {_location}");
                throw new DeviceConnectionException("Connection test failed", ex);
            }
            finally
            {
                //_deviceLock.Release();
            }
        }

        public async Task<FiscalResult> ProcessInvoice(InvoiceData invoice)
        {
            //await _deviceLock.WaitAsync();
            try
            {
                _isSimulation = true;
                if (!_isConnected)
                {
                    await Connect();
                }
                if (_isSimulation)
                {
                    return SimulateTremol(invoice);
                }

                

                try
                {
                    // Open fiscal receipt
                    _fp.OpenInvoiceWithFreeCustomerData(
                        invoice.CustomerName,
                        invoice.CustomerPIN,
                        invoice.HeadQuarters ?? string.Empty,
                        invoice.Address ?? string.Empty,
                        invoice.PostalCodeAndCity ?? string.Empty,
                        invoice.ExemptionNum ?? string.Empty,
                        invoice.TraderSystemInvNum ?? invoice.InvoiceNumber
                    );

                    // Process each line
                    foreach (var line in invoice.Lines)
                    {
                        if (!string.IsNullOrEmpty(line.HSCode))
                        {
                            _fp.SellPLUfromExtDB_HS(
                                line.Description,
                                line.UnitPrice,
                                line.HSCode,
                                line.Quantity,
                                line.DiscountPercentage
                            );
                        }
                        else
                        {
                            _fp.SellPLUfromExtDB(
                                line.Description,
                                OptionVATClass.VAT_Class_A,
                                line.UnitPrice,
                                line.MeasureUnit ?? string.Empty,
                                string.Empty,
                                string.Empty,
                                line.VATRate,
                                line.Quantity,
                                line.DiscountPercentage
                            );
                        }
                    }

                    // Close receipt and get result
                    var result = _fp.CloseReceipt();

                    return new FiscalResult
                    {
                        Success = true,
                        CUIN = result.InvoiceNum,
                        QRCodeData = result.QRcode,
                        QRCodePath = result.QRcode,
                        DeviceSerial = _fp.ReadCUnumbers().SerialNumber,
                        FiscalDateTime = _fp.ReadDateTime(),
                        DocumentType = "INV",
                        Location = _location,
                        TotalAmount = Convert.ToInt32(invoice.TotalAmount),
                        VATAmount = invoice.VATAmount,
                        DocumentId = invoice.Id
                    };
                }
                catch (Exception ex)
                {
                    // Critical: Cancel any open receipt before throwing the error
                    try
                    {
                        if (_fp.ReadStatus().Opened_Fiscal_Receipt)
                        {
                            _logger.LogWarning($"Canceling open receipt due to error for invoice {invoice.InvoiceNumber}");
                            _fp.CancelReceipt();
                        }
                    }
                    catch (Exception cancelEx)
                    {
                        _logger.LogError(cancelEx, $"Error canceling receipt for invoice {invoice.InvoiceNumber}");
                        // Continue with original exception
                    }

                    _logger.LogError(ex, $"Error processing invoice {invoice.InvoiceNumber}");
                    throw new DeviceProcessingException($"Failed to process invoice: {ex.Message}", ex);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error in process invoice {invoice.InvoiceNumber}");
                throw;
            }
            finally
            {
               // _deviceLock.Release();
            }
        }

        public async Task<FiscalResult> ProcessCreditNote(InvoiceData creditNote, string baseInvoiceCUIN)
        {
            //await _deviceLock.WaitAsync();
            try
            {
                _isSimulation = true;
                if (!_isConnected)
                {
                    await Connect();
                }
                if (_isSimulation)
                {
                    var result = SimulateTremol(creditNote);
                    result.DocumentType = "CRN";
                    return result;
                }

                

                try
                {
                    _fp.OpenCreditNoteWithFreeCustomerData(
                        creditNote.CustomerName,
                        creditNote.CustomerPIN,
                        creditNote.HeadQuarters ?? string.Empty,
                        creditNote.Address ?? string.Empty,
                        creditNote.PostalCodeAndCity ?? string.Empty,
                        creditNote.ExemptionNum ?? string.Empty,
                        baseInvoiceCUIN,
                        creditNote.TraderSystemInvNum ?? creditNote.InvoiceNumber
                    );

                    // Process lines similar to invoice
                    foreach (var line in creditNote.Lines)
                    {
                        // Process credit note lines
                        // Use negative quantities for credit notes
                        var quantity = -Math.Abs(line.Quantity);
                        
                        if (!string.IsNullOrEmpty(line.HSCode))
                        {
                            _fp.SellPLUfromExtDB_HS(
                                line.Description,
                                line.UnitPrice,
                                line.HSCode,
                                quantity,
                                line.DiscountPercentage
                            );
                        }
                        else
                        {
                            _fp.SellPLUfromExtDB(
                                line.Description,
                                OptionVATClass.VAT_Class_A,
                                line.UnitPrice,
                                line.MeasureUnit ?? string.Empty,
                                string.Empty,
                                string.Empty,
                                line.VATRate,
                                quantity,
                                line.DiscountPercentage
                            );
                        }
                    }

                    var result = _fp.CloseReceipt();

                    return new FiscalResult
                    {
                        Success = true,
                        CUIN = result.InvoiceNum,
                        QRCodeData = result.QRcode,
                        QRCodePath = result.QRcode,
                        DeviceSerial = _fp.ReadCUnumbers().SerialNumber,
                        FiscalDateTime = _fp.ReadDateTime(),
                        DocumentType = "CRN",
                        Location = _location,
                        TotalAmount = Convert.ToInt32(creditNote.TotalAmount),
                        VATAmount = creditNote.VATAmount,
                        DocumentId = creditNote.Id
                    };
                }
                catch (Exception ex)
                {
                    // Critical: Cancel any open receipt before throwing the error
                    try
                    {
                        if (_fp.ReadStatus().Opened_Fiscal_Receipt)
                        {
                            _logger.LogWarning($"Canceling open receipt due to error for credit note {creditNote.InvoiceNumber}");
                            _fp.CancelReceipt();
                        }
                    }
                    catch (Exception cancelEx)
                    {
                        _logger.LogError(cancelEx, $"Error canceling receipt for credit note {creditNote.InvoiceNumber}");
                        // Continue with original exception
                    }

                    _logger.LogError(ex, $"Error processing credit note {creditNote.InvoiceNumber}");
                    throw new DeviceProcessingException($"Failed to process credit note: {ex.Message}", ex);
                }
            }
            finally
            {
                //_deviceLock.Release();
            }
        }

        private FiscalResult SimulateTremol(InvoiceData invoice)
        {
            // Simulate some processing delay
            Task.Delay(50).Wait();

            return new FiscalResult
            {
                Success = true,
                CUIN = "KRA" + DateTime.Now.ToString("yyMMddHHmmss") + "CUIN",
                QRCodeData = $"https://kra.go.ke/verify?id={Guid.NewGuid():N}",
                QRCodePath = $"https://etims.kra.co.ke/" + "KRA" + invoice.InvoiceNumber + "CUIN",
                DeviceSerial = _config.SerialNumber,
                Location = invoice.Location,
                FiscalDateTime = DateTime.Now,
                TotalAmount = Convert.ToInt32(invoice.TotalAmount),
                VATAmount = invoice.VATAmount,
                DocumentId = invoice.Id
            };
        }

        public string GetLocation()
        {
            return _location;
        }

        public async Task<DeviceStatus> GetStatus()
        {
            //await _deviceLock.WaitAsync();
            try
            {
                if (_isSimulation)
                {
                    return new DeviceStatus
                    {
                        IsOnline = true,
                        IsFiscalized = true,
                        HasPendingTransactions = false,
                        LastInvoiceNumber = "SIM000123",
                        LastEODDate = DateTime.Now,
                        PendingTransactionCount = 0,
                        DeviceIP = _config.IPAddress,
                        Metrics = new Dictionary<string, string>
                        {
                            { "LastSync", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") },
                            { "Memory", "75%" },
                            { "Battery", "100%" }
                        }
                    };
                }

                if (!_isConnected)
                {
                    await Connect();
                }

                var status = _fp.ReadStatus();
                var diagnostics = _fp.ReadDiagnostics();

                return new DeviceStatus
                {
                    IsOnline = _isConnected,
                    IsFiscalized = status.CU_fiscalized,
                    HasPendingTransactions = status.Unsent_receipts,
                    LastInvoiceNumber = diagnostics.LastInvoiceCUNum,
                    LastEODDate = DateTime.ParseExact(diagnostics.LastEODDate, "ddMMyy", null),
                    PendingTransactionCount = int.Parse(diagnostics.InvoicesSent),
                    DeviceIP = _config.IPAddress,
                    Metrics = new Dictionary<string, string>
                    {
                        { "LastSync", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") },
                        //{ "FreeMemory", diagnostics.FreeFM },
                        { "SerialNumber", _fp.ReadCUnumbers().SerialNumber }
                    }
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error getting device status for location {_location}");
                throw new DeviceStatusException("Failed to get device status", ex);
            }
            finally
            {
                //_deviceLock.Release();
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_isDisposed)
                return;

            if (disposing)
            {
                try
                {
                    _deviceLock.Wait();
                    try
                    {
                        if (_isConnected && !_isSimulation)
                        {
                            try
                            {
                                // Check if there's an open receipt and cancel it
                                if (_fp.ReadStatus().Opened_Fiscal_Receipt)
                                {
                                    _fp.CancelReceipt();
                                    _logger.LogWarning($"Canceled open receipt during disposal for device {_config.SerialNumber}");
                                }
                            }
                            catch (Exception ex)
                            {
                                _logger.LogWarning(ex, "Error checking open receipt status during disposal");
                            }

                            // Close the device connection regardless
                            _fp.ServerCloseDeviceConnection();
                            _isConnected = false;
                            _logger.LogInformation($"Closed connection for device {_config.SerialNumber}");
                        }
                    }
                    finally
                    {
                        _deviceLock.Release();
                    }

                    _deviceLock.Dispose();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, $"Error disposing device connection for location {_location}");
                }
            }

            _isDisposed = true;
        }

        ~TremolConnection()
        {
            Dispose(false);
        }
    }

    public class DeviceConnectionException : Exception
    {
        public DeviceConnectionException(string message, Exception innerException)
            : base(message, innerException) { }
    }

    public class DeviceProcessingException : Exception
    {
        public DeviceProcessingException(string message, Exception innerException)
            : base(message, innerException) { }
    }

    public class DeviceStatusException : Exception
    {
        public DeviceStatusException(string message, Exception innerException)
            : base(message, innerException) { }
    }
}