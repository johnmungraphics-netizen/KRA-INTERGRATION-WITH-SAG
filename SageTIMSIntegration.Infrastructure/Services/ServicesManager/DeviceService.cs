using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;
using SageTIMSIntegration.Infrastructure.Data.SQLite;
using SageTIMSIntegration.Infrastructure.Data.SQLServer;
using SageTIMSIntegration.Infrastructure.Services.TremolDevice;
using System.Linq;
using System.Text.RegularExpressions;

namespace SageTIMSIntegration.Infrastructure.Services.ServicesManager
{
    public class DeviceService : IDeviceManager
    {
        private readonly ILogger<DeviceService> _logger;
        private readonly ConfigurationRepository _configRepo;
        private readonly ILoggerFactory _loggerFactory;
        private readonly Dictionary<string, TremolConnection> _deviceConnections;
        private readonly object _connectionLock = new object();
        private readonly Dictionary<string, DeviceConfiguration> _locationDeviceMap;
        private readonly DatabaseContext _databaseContext;

        public DeviceService(
            ILogger<DeviceService> logger,
            ConfigurationRepository configRepo,
            ILoggerFactory loggerFactory,
            DatabaseContext databaseContext)
        {
            _logger = logger;
            _configRepo = configRepo;
            _loggerFactory = loggerFactory;
            _databaseContext = databaseContext;
            _deviceConnections = new Dictionary<string, TremolConnection>();
            _locationDeviceMap = new Dictionary<string, DeviceConfiguration>(StringComparer.OrdinalIgnoreCase);
            
            // Initialize asynchronously but handle task properly
            Task.Run(async () => await Initialize()).Wait();
        }

        public async Task Initialize()
        {
            try
            {
                // Load all device configurations
                var devices = await _configRepo.GetDeviceConfigurations();

                // Build location-to-device mapping
                lock (_connectionLock)
                {
                    _locationDeviceMap.Clear();
                    foreach (var device in devices.Where(d => d.IsActive))
                    {
                        foreach (var location in device.Locations.Where(l => l.IsActive))
                        {
                            if (!string.IsNullOrEmpty(location.FilterCondition))
                            {
                                _logger.LogInformation("Mapping location pattern '{Pattern}' to device {DeviceId}",
                                    location.FilterCondition, device.SerialNumber);
                                _locationDeviceMap[location.FilterCondition] = device;
                            }

                            // Also map the specific locationId for direct lookups
                            if (!string.IsNullOrEmpty(location.LocationId))
                            {
                                _locationDeviceMap[location.LocationId] = device;
                            }
                        }

                        // Pre-create connections (but don't connect yet)
                        if (!_deviceConnections.ContainsKey(device.SerialNumber))
                        {
                            var logger = _loggerFactory.CreateLogger<TremolConnection>();
                            var connection = new TremolConnection(logger, device,
                                device.Parameters.TryGetValue("ZFPLabServerAddress", out var address) ? address : "localhost");
                            _deviceConnections[device.SerialNumber] = connection;
                        }
                    }
                }

                _logger.LogInformation("Device service initialized with {DeviceCount} devices and {LocationCount} location mappings",
                    devices.Count, _locationDeviceMap.Count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error initializing device service");
                throw;
            }
        }

        public async Task<List<DeviceConfiguration>> GetAllDevices()
        {
            try
            {
                return await _configRepo.GetDeviceConfigurations();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting device configurations");
                throw;
            }
        }

        public async Task<ITremolConnection> GetDevice(string deviceId)
        {
            try
            {
                // First, check if this is a device serial number
                if (_deviceConnections.TryGetValue(deviceId, out var directConnection))
                {
                    return directConnection;
                }

                // Next, check if this is a location identifier
                if (_locationDeviceMap.TryGetValue(deviceId, out var mappedDevice))
                {
                    return GetOrCreateConnection(mappedDevice);
                }

                // If no direct match, try pattern matching (expensive, so do this last)
                var deviceConfig = await FindDeviceByLocationPattern(deviceId);
                if (deviceConfig != null)
                {
                    return GetOrCreateConnection(deviceConfig);
                }

                _logger.LogWarning("No device found for identifier {DeviceId}", deviceId);
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting device {DeviceId}", deviceId);
                throw;
            }
        }

        public async Task<ITremolConnection> GetDeviceForDocument(InvoiceData document)
        {
            // This is the centralized method for determining which device to use for a document
            try
            {
                if (document == null)
                {
                    _logger.LogError("Cannot determine device for null document");
                    throw new ArgumentNullException(nameof(document));
                }

                // Special handling for credit notes
                if (document.DocType == 1) // Credit Note
                {
                    string location = document.Location;

                    // If location is null, try to get it from the base invoice
                    if (string.IsNullOrEmpty(location))
                    {
                        _logger.LogInformation("Credit note {DocumentId} has no location, attempting to get location from base invoice", document.Id);

                        // First, check if we have a linked document ID
                        if ((document.iLinkedDocID.HasValue && document.iLinkedDocID.Value > 0) || (!string.IsNullOrEmpty(document.DeliveryNote) && int.TryParse(document.DeliveryNote, out int baseInvoiceId) && baseInvoiceId > 0))
                        {
                            var baseInvoice = await _databaseContext.GetBaseInvoice(document.Id);
                            if (baseInvoice.HasValue && !string.IsNullOrEmpty(baseInvoice.Value.Location))
                            {
                                location = baseInvoice.Value.Location;
                                _logger.LogInformation("Using location {Location} from base invoice {BaseInvoiceId} for credit note {DocumentId}",
                                    location, baseInvoice.Value.DocEntry, document.Id);
                            }
                        }

                    }

                    // For linked credit notes, check if we must use the same device as the original invoice
                    if ((document.iLinkedDocID.HasValue && document.iLinkedDocID.Value > 0) || (!string.IsNullOrEmpty(document.DeliveryNote) && int.TryParse(document.DeliveryNote, out int baseInvoiceId1) && baseInvoiceId1 > 0))
                    {
                        var validation = await _databaseContext.ValidateCreditNote(document.Id);
                        if (validation.IsValid && !string.IsNullOrEmpty(validation.DeviceNo))
                        {
                            _logger.LogInformation("Credit note {DocumentId} will use device {DeviceId} from the base invoice",
                                document.Id, validation.DeviceNo);
                            return await GetDevice(validation.DeviceNo);
                        }
                    }

                    // Continue with location-based mapping using the potentially inherited location
                    if (string.IsNullOrEmpty(location))
                    {
                        _logger.LogWarning("Document {DocumentId} has no location specified and no location found from base invoice", document.Id);

                        // Try to find a default device instead of throwing
                        var devices = await GetAllDevices();
                        var defaultDevice = devices.FirstOrDefault(d =>
                            d.IsActive && d.Locations.Any(l => l.IsActive && l.IsDefault));

                        if (defaultDevice != null)
                        {
                            _logger.LogWarning("Using default device {DeviceId} for credit note {DocumentId} with no location",
                                defaultDevice.SerialNumber, document.Id);
                            return GetOrCreateConnection(defaultDevice);
                        }

                        // If no default device, then we have to throw
                        throw new DeviceNotFoundException($"No location specified for document {document.Id} and no default device configured");
                    }

                    document.Location = location; // Update the document with the inherited location
                }

                // Standard location-based mapping
                var documentLocation = document.Location;
                if (string.IsNullOrEmpty(documentLocation))
                {
                    _logger.LogWarning("Document {DocumentId} has no location specified", document.Id);

                    // Try to find a default device
                    var devices = await GetAllDevices();
                    var defaultDevice = devices.FirstOrDefault(d =>
                        d.IsActive && d.Locations.Any(l => l.IsActive && l.IsDefault));

                    if (defaultDevice != null)
                    {
                        _logger.LogWarning("Using default device {DeviceId} for document {DocumentId} with no location",
                            defaultDevice.SerialNumber, document.Id);
                        return GetOrCreateConnection(defaultDevice);
                    }

                    throw new DeviceNotFoundException($"No location specified for document {document.Id} and no default device configured");
                }

                // First, direct location lookup
                if (_locationDeviceMap.TryGetValue(documentLocation, out var mappedDevice))
                {
                    _logger.LogInformation("Document {DocumentId} mapped to device {DeviceId} via direct location match",
                        document.Id, mappedDevice.SerialNumber);
                    return GetOrCreateConnection(mappedDevice);
                }

                // Then try pattern matching
                var deviceConfig = await FindDeviceByLocationPattern(documentLocation);
                if (deviceConfig != null)
                {
                    _logger.LogInformation("Document {DocumentId} mapped to device {DeviceId} via pattern match",
                        document.Id, deviceConfig.SerialNumber);
                    return GetOrCreateConnection(deviceConfig);
                }

                // If no device found, check for a default device
                var allDevices = await GetAllDevices();
                var fallbackDevice = allDevices.FirstOrDefault(d =>
                    d.IsActive && d.Locations.Any(l => l.IsActive && l.IsDefault));

                if (fallbackDevice != null)
                {
                    _logger.LogWarning("No specific device found for location {Location}. Using default device {DeviceId}",
                        documentLocation, fallbackDevice.SerialNumber);
                    return GetOrCreateConnection(fallbackDevice);
                }

                _logger.LogError("No device found for location {Location}", documentLocation);
                throw new DeviceNotFoundException($"No device configured for location {documentLocation}");
            }
            catch (DeviceNotFoundException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting device for document {DocumentId}", document.Id);
                throw;
            }
        }
        public async Task<ITremolConnection> GetDeviceForLocation(string location)
        {
            try
            {
                // Simple device selection based on location without credit note validation logic
                if (string.IsNullOrEmpty(location))
                {
                    _logger.LogWarning("No location specified, trying to find a default device");

                    // Find default device
                    var devices = await GetAllDevices();
                    var defaultDevice = devices.FirstOrDefault(d =>
                        d.IsActive && d.Locations.Any(l => l.IsActive && l.IsDefault));

                    if (defaultDevice != null)
                    {
                        _logger.LogInformation("Using default device {DeviceId} for location with no location specified",
                            defaultDevice.SerialNumber);
                        return GetOrCreateConnection(defaultDevice);
                    }

                    throw new DeviceNotFoundException("No location specified and no default device found");
                }

                // Direct location lookup
                if (_locationDeviceMap.TryGetValue(location, out var mappedDevice))
                {
                    _logger.LogInformation("Location {Location} mapped to device {DeviceId} via direct match",
                        location, mappedDevice.SerialNumber);
                    return GetOrCreateConnection(mappedDevice);
                }

                // Pattern matching
                var deviceConfig = await FindDeviceByLocationPattern(location);
                if (deviceConfig != null)
                {
                    _logger.LogInformation("Location {Location} mapped to device {DeviceId} via pattern match",
                        location, deviceConfig.SerialNumber);
                    return GetOrCreateConnection(deviceConfig);
                }

                // Try default device
                var allDevices = await GetAllDevices();
                var fallbackDevice = allDevices.FirstOrDefault(d =>
                    d.IsActive && d.Locations.Any(l => l.IsActive && l.IsDefault));

                if (fallbackDevice != null)
                {
                    _logger.LogWarning("No specific device found for location {Location}. Using default device {DeviceId}",
                        location, fallbackDevice.SerialNumber);
                    return GetOrCreateConnection(fallbackDevice);
                }

                _logger.LogError("No device found for location {Location}", location);
                throw new DeviceNotFoundException($"No device configured for location {location}");
            }
            catch (DeviceNotFoundException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting device for location {Location}", location);
                throw;
            }
        }
        private async Task<DeviceConfiguration> FindDeviceByLocationPattern(string location)
        {
            if (string.IsNullOrEmpty(location))
                return null;

            foreach (var kvp in _locationDeviceMap)
            {
                var pattern = kvp.Key;
                if (pattern.Contains("*") || pattern.Contains("?"))
                {
                    var regex = new Regex("^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                        RegexOptions.IgnoreCase);

                    if (regex.IsMatch(location))
                    {
                        return kvp.Value;
                    }
                }
            }

            return null;
        }

        public async Task InitializeDevice(DeviceConfiguration config)
        {
            try
            {
                await _configRepo.SaveDeviceConfiguration(config);

                // Update local mapping
                lock (_connectionLock)
                {
                    foreach (var location in config.Locations.Where(l => l.IsActive))
                    {
                        if (!string.IsNullOrEmpty(location.FilterCondition))
                        {
                            _locationDeviceMap[location.FilterCondition] = config;
                        }
                        if (!string.IsNullOrEmpty(location.LocationId))
                        {
                            _locationDeviceMap[location.LocationId] = config;
                        }
                    }
                }

                var connection = GetOrCreateConnection(config);
                await connection.Connect();
                _logger.LogInformation("Device {DeviceId} initialized successfully", config.SerialNumber);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error initializing device {DeviceId}", config.SerialNumber);
                throw;
            }
        }

        public async Task<DeviceDiagnostics> GetDiagnostics(string deviceId)
        {
            try
            {
                var device = await GetDevice(deviceId) as TremolConnection;
                if (device == null)
                    throw new DeviceNotFoundException($"Device {deviceId} not found");

                var status = await device.GetStatus();
                return new DeviceDiagnostics
                {
                    DeviceSerial = deviceId,
                    DeviceType = DeviceType.AType,
                    IsOnline = status.IsOnline,
                    LastInvoiceNumber = status.LastInvoiceNumber,
                    LastEODDate = status.LastEODDate.ToString("ddMMyy"),
                    IsFiscalized = status.IsFiscalized,
                    HasPendingTransactions = status.HasPendingTransactions,
                    InvoicesSent = status.PendingTransactionCount
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting diagnostics for device {DeviceId}", deviceId);
                throw;
            }
        }

        public async Task TestConnection(string deviceId)
        {
            try
            {
                var device = await GetDevice(deviceId);
                if (device == null)
                    throw new DeviceNotFoundException($"Device {deviceId} not found");

                await device.Connect();
                _logger.LogInformation("Connection test successful for device {DeviceId}", deviceId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Connection test failed for device {DeviceId}", deviceId);
                throw;
            }
        }

        public async Task<DeviceStatus> GetStatus(string deviceId)
        {
            try
            {
                var device = await GetDevice(deviceId) as TremolConnection;
                if (device == null)
                    throw new DeviceNotFoundException($"Device {deviceId} not found");

                return await device.GetStatus();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting status for device {DeviceId}", deviceId);
                throw;
            }
        }

        private ITremolConnection GetOrCreateConnection(DeviceConfiguration config)
        {
            if (config == null)
                throw new ArgumentNullException(nameof(config));

            lock (_connectionLock)
            {
                if (!_deviceConnections.TryGetValue(config.SerialNumber, out var connection))
                {
                    var tremolLogger = _loggerFactory.CreateLogger<TremolConnection>();

                    // Get ZFPLabServerAddress from parameters or use default
                    string zfpAddress = "http://localhost:4444/";
                    if (config.Parameters != null && config.Parameters.TryGetValue("ZFPLabServerAddress", out var address))
                    {
                        zfpAddress = address;
                    }

                    connection = new TremolConnection(tremolLogger, config, zfpAddress);
                    _deviceConnections[config.SerialNumber] = connection;
                }

                return connection;
            }
        }
    }

    public class DeviceNotFoundException : Exception
    {
        public DeviceNotFoundException(string message) : base(message) { }
    }
}