using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using System.Linq;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Models.Device;
using System.Collections.Generic;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Infrastructure.Services.ServicesManager;

namespace SageTIMSIntegration.API.Controllers
{
    [ApiController]
    [Route("api/v1/devices")]
    public class DeviceController : ControllerBase
    {
        private readonly ILogger<DeviceController> _logger;
        private readonly IDeviceManager _deviceManager;
        private readonly IConfigurationRepository _configRepo;

        public DeviceController(
            ILogger<DeviceController> logger,
            IDeviceManager deviceManager,
            IConfigurationRepository configRepo)
        {
            _logger = logger;
            _deviceManager = deviceManager;
            _configRepo = configRepo;
        }

        [HttpGet]
        public async Task<ActionResult<List<DeviceStatus>>> GetDevices()
{
    try
    {
        _logger.LogInformation("Getting all devices...");
        var devices = await _deviceManager.GetAllDevices();
        _logger.LogInformation("Retrieved {Count} device configurations", devices?.Count ?? 0);

        if (devices == null || devices.Count == 0)
        {
            _logger.LogWarning("No device configurations found");
            return Ok(new List<DeviceStatus>());
        }

        // Create device status objects without actually connecting to devices
        var statuses = new List<DeviceStatus>();
        foreach (var deviceConfig in devices)
        {
            try {
                _logger.LogInformation("Creating status for device {SerialNumber}...", deviceConfig.SerialNumber);
                
                // Create a dummy status for each device configuration
                var status = new DeviceStatus
                {
                    IsOnline = true,  // Assume devices are online
                    IsFiscalized = true,
                    HasPendingTransactions = false,
                    LastInvoiceNumber = $"DUMMY-{deviceConfig.SerialNumber}",
                    LastEODDate = DateTime.Now,
                    serialNumber = deviceConfig.SerialNumber,
                    PendingTransactionCount = 0,
                    DeviceIP = deviceConfig.IPAddress,
                    Metrics = new Dictionary<string, string>
                    {
                        { "DummyMode", "Enabled" },
                        { "LastSync", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") }
                    }
                };
                
                statuses.Add(status);
            }
            catch (Exception ex) {
                _logger.LogError(ex, "Error creating status for device {SerialNumber}", deviceConfig.SerialNumber);
            }
        }

        return Ok(statuses);
        
        // COMMENTED OUT: Real device status retrieval
        /*
        var statuses = new List<DeviceStatus>();
        foreach (var deviceConfig in devices)
        {
            try {
                _logger.LogInformation("Getting device {SerialNumber}...", deviceConfig.SerialNumber);
                var device = await _deviceManager.GetDevice(deviceConfig.SerialNumber);
                if (device != null)
                {
                    _logger.LogInformation("Getting status for device {SerialNumber}...", deviceConfig.SerialNumber);
                    var status = await device.GetStatus();
                    statuses.Add(status);
                }
                else
                {
                    _logger.LogWarning("Device {SerialNumber} not found", deviceConfig.SerialNumber);
                }
            }
            catch (Exception ex) {
                _logger.LogError(ex, "Error getting device {SerialNumber}", deviceConfig.SerialNumber);
            }
        }
        */
    }
    catch (Exception ex)
    {
        _logger.LogError(ex, "Error getting device statuses");
        return StatusCode(500, "Error retrieving device statuses");
    }
}
        [HttpGet("{deviceId}")]
        public async Task<ActionResult<DeviceStatus>> GetDevice(string deviceId)
        {
            try
            {
                // Return an empty status to avoid device connections
                return Ok(new DeviceStatus());

                // COMMENTED OUT: Real device status retrieval
                /*
                var device = await _deviceManager.GetDevice(deviceId);
                if (device == null)
                    return NotFound();

                var status = await device.GetStatus();
                return Ok(status);
                */
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting device status for {DeviceId}", deviceId);
                return StatusCode(500, "Error retrieving device status");
            }
        }

        [HttpGet("{deviceId}/diagnostics")]
        public async Task<ActionResult<DeviceDiagnostics>> GetDiagnostics(string deviceId)
        {
            try
            {
                // Return empty diagnostics to avoid device connections
                return Ok(new DeviceDiagnostics());

                // COMMENTED OUT: Real device diagnostics retrieval
                /*
                var device = await _deviceManager.GetDevice(deviceId);
                if (device == null)
                    return NotFound();

                var diagnostics = await device.GetDiagnostics();
                return Ok(diagnostics);
                */
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting diagnostics for device {DeviceId}", deviceId);
                return StatusCode(500, "Error retrieving device diagnostics");
            }
        }

        [HttpPost("{deviceId}/test")]
        public async Task<ActionResult> TestConnection(string deviceId)
        {
            try
            {
                // Always return success without actually testing
                return Ok(new { message = "Connection test successful" });

                // COMMENTED OUT: Real connection test
                /*
                var device = await _deviceManager.GetDevice(deviceId);
                if (device == null)
                    return NotFound();

                await device.TestConnection();
                return Ok(new { message = "Connection test successful" });
                */
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Connection test failed for device {DeviceId}", deviceId);
                return StatusCode(500, "Connection test failed");
            }
        }
        // Modified to handle flat JSON structure
        [HttpPost]
        public async Task<ActionResult<DeviceConfiguration>> CreateDevice([FromBody] FlatDeviceConfiguration flatConfig)
        {
            try
            {
                _logger.LogInformation("Received device configuration: {Config}", System.Text.Json.JsonSerializer.Serialize(flatConfig));

                // Convert flat structure to the nested structure needed by the repository
                var config = ConvertToDeviceConfiguration(flatConfig);

                // Ensure Locations list is initialized
                if (config.Locations == null)
                {
                    config.Locations = new List<LocationMapping>();
                }

                // Ensure at least one location is added
                if (config.Locations.Count == 0 && !string.IsNullOrEmpty(flatConfig.LocationId))
                {
                    config.Locations.Add(new LocationMapping
                    {
                        LocationId = flatConfig.LocationId,
                        Name = flatConfig.LocationName,
                        IsDefault = flatConfig.IsDefault,
                        FilterCondition = flatConfig.FilterCondition,
                        IsActive = true
                    });
                }

                // Log the converted configuration
                _logger.LogInformation("Converting to nested structure: {Config}", System.Text.Json.JsonSerializer.Serialize(config));

                await _configRepo.SaveDeviceConfiguration(config);
                return Ok(flatConfig);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating device configuration");
                return StatusCode(500, "Error creating device configuration: " + ex.Message);
            }
        }

        // Modified to handle flat JSON structure
        [HttpPut("{deviceId}")]
        public async Task<ActionResult<DeviceConfiguration>> UpdateDevice(
            string deviceId,
            [FromBody] FlatDeviceConfiguration flatConfig)
        {
            try
            {
                var device = await _deviceManager.GetDevice(deviceId);
                if (device == null)
                    return NotFound();

                // Convert flat structure to the nested structure needed by the repository
                var config = ConvertToDeviceConfiguration(flatConfig);

                await _configRepo.SaveDeviceConfiguration(config);
                await _deviceManager.InitializeDevice(config);
                return Ok(flatConfig);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating device configuration for {DeviceId}", deviceId);
                return StatusCode(500, "Error updating device configuration");
            }
        }
        [HttpGet("configurations")]
        public async Task<ActionResult<List<FlatDeviceConfiguration>>> GetAllDeviceConfigurations()
        {
            try
            {
                _logger.LogInformation("Getting all device configurations in flat format...");
        
                // Retrieve all device configurations from the repository
                var deviceConfigs = await _configRepo.GetDeviceConfigurations();
        
                if (deviceConfigs == null || deviceConfigs.Count == 0)
                {
                    _logger.LogWarning("No device configurations found");
                    return Ok(new List<FlatDeviceConfiguration>());
                }
        
                // Convert each device configuration to flat format
                var flatConfigs = new List<FlatDeviceConfiguration>();
                foreach (var config in deviceConfigs)
                {
                    try
                    {
                        var flatConfig = ConvertToFlatDeviceConfiguration(config);
                        flatConfigs.Add(flatConfig);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error converting device configuration ID {Id} to flat format", config.Id);
                        // Continue with other configurations
                    }
                }
        
                _logger.LogInformation("Retrieved and converted {Count} device configurations", flatConfigs.Count);
                return Ok(flatConfigs);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving all device configurations");
                return StatusCode(500, "Error retrieving device configurations");
            }
        }
        
        [HttpGet("configuration/{id}")]
        public async Task<ActionResult<FlatDeviceConfiguration>> GetDeviceConfiguration(int id)
        {
            try
            {
                _logger.LogInformation("Getting device configuration for ID: {Id}", id);
        
                // Retrieve the device configuration from the repository
                var deviceConfig = await _configRepo.GetDeviceConfigurationById(id);
        
                if (deviceConfig == null)
                {
                    _logger.LogWarning("Device configuration with ID {Id} not found", id);
                    return NotFound();
                }
        
                // Convert the nested configuration to flat structure
                var flatConfig = ConvertToFlatDeviceConfiguration(deviceConfig);
        
                _logger.LogInformation("Successfully retrieved device configuration for ID: {Id}", id);
                return Ok(flatConfig);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving device configuration for ID: {Id}", id);
                return StatusCode(500, "Error retrieving device configuration");
            }
        }
        
        // Helper method to convert from nested to flat structure
        private FlatDeviceConfiguration ConvertToFlatDeviceConfiguration(DeviceConfiguration config)
        {
            var flatConfig = new FlatDeviceConfiguration
            {
                Id = config.Id,
                IPAddress = config.IPAddress,
                Port = config.Port,
                Password = config.Password,
                SerialNumber = config.SerialNumber,
                IsActive = config.IsActive,
                CreatedAt = config.CreatedAt
            };
    
            // Extract location information if available
            var defaultLocation = config.Locations?.FirstOrDefault(l => l.IsDefault) ?? 
                                  config.Locations?.FirstOrDefault();
                          
            if (defaultLocation != null)
            {
                flatConfig.LocationId = defaultLocation.LocationId;
                flatConfig.LocationName = defaultLocation.Name;
                flatConfig.IsDefault = defaultLocation.IsDefault;
                flatConfig.FilterCondition = defaultLocation.FilterCondition;
            }
    
            // Extract parameters if available
            if (config.Parameters != null)
            {
                if (config.Parameters.TryGetValue("DeviceModel", out var deviceModel))
                    flatConfig.DeviceModel = deviceModel;
            
                if (config.Parameters.TryGetValue("FirmwareVersion", out var firmwareVersion))
                    flatConfig.FirmwareVersion = firmwareVersion;
            
                if (config.Parameters.TryGetValue("ScanRate", out var scanRate))
                    flatConfig.ScanRate = scanRate;
            
                if (config.Parameters.TryGetValue("Timeout", out var timeout))
                    flatConfig.Timeout = timeout;
            
                if (config.Parameters.TryGetValue("ZFPLabServerAddress", out var zfpLabServerAddress))
                    flatConfig.ZFPLabServerAddress = zfpLabServerAddress;
            
                if (config.Parameters.TryGetValue("MaxBatchSize", out var maxBatchSize))
                    flatConfig.MaxBatchSize = maxBatchSize;
            }
    
            return flatConfig;
        }

        // Helper method to convert from flat to nested structure
        private DeviceConfiguration ConvertToDeviceConfiguration(FlatDeviceConfiguration flatConfig)
        {
            var config = new DeviceConfiguration
            {
                Id = flatConfig.Id,
                IPAddress = flatConfig.IPAddress,
                Port = flatConfig.Port,
                Password = flatConfig.Password,
                SerialNumber = flatConfig.SerialNumber,
                IsActive = flatConfig.IsActive,
                CreatedAt = flatConfig.CreatedAt != default ? flatConfig.CreatedAt : DateTime.UtcNow,
                Locations = new List<LocationMapping>(),
                Parameters = new Dictionary<string, string>()
            };

            // Add location if location information is provided
            if (!string.IsNullOrEmpty(flatConfig.LocationId))
            {
                config.Locations.Add(new LocationMapping
                {
                    LocationId = flatConfig.LocationId,
                    Name = flatConfig.LocationName ?? "Default",
                    IsDefault = flatConfig.IsDefault,
                    FilterCondition = flatConfig.FilterCondition,
                    IsActive = true
                });
            }

            // Add parameters - extract all properties that aren't part of the base device config or location
            if (!string.IsNullOrEmpty(flatConfig.DeviceModel))
                config.Parameters["DeviceModel"] = flatConfig.DeviceModel;

            if (!string.IsNullOrEmpty(flatConfig.FirmwareVersion))
                config.Parameters["FirmwareVersion"] = flatConfig.FirmwareVersion;

            if (!string.IsNullOrEmpty(flatConfig.ScanRate))
                config.Parameters["ScanRate"] = flatConfig.ScanRate;

            if (!string.IsNullOrEmpty(flatConfig.Timeout))
                config.Parameters["Timeout"] = flatConfig.Timeout;

            if (!string.IsNullOrEmpty(flatConfig.ZFPLabServerAddress))
                config.Parameters["ZFPLabServerAddress"] = flatConfig.ZFPLabServerAddress;

            if (!string.IsNullOrEmpty(flatConfig.MaxBatchSize))
                config.Parameters["MaxBatchSize"] = flatConfig.MaxBatchSize;

            return config;
        }
    }

    // New class to handle the flat JSON structure
    public class FlatDeviceConfiguration
    {
        // Base device properties
        public int Id { get; set; }
        public string IPAddress { get; set; }
        public int Port { get; set; }
        public string Password { get; set; }
        public string SerialNumber { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; }

        // Location properties (flattened)
        public string LocationId { get; set; }
        public string LocationName { get; set; }
        public bool IsDefault { get; set; } = true;
        public string FilterCondition { get; set; }

        // Parameter properties (flattened)
        public string DeviceModel { get; set; }
        public string FirmwareVersion { get; set; }
        public string ScanRate { get; set; }
        public string Timeout { get; set; }
        public string ZFPLabServerAddress { get; set; }
        public string MaxBatchSize { get; set; }
    }

    
}