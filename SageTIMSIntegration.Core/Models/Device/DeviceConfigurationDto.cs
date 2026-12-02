using System;
using System.ComponentModel.DataAnnotations;

namespace SageTIMSIntegration.Core.Models.Device
{
    /// <summary>
    /// Flattened DTO for device configuration that maps to the new request format
    /// </summary>
    public class DeviceConfigurationDto
    {
        // Device properties
        public int Id { get; set; }
        [Required]
        public string IPAddress { get; set; }
        [Required]
        public int Port { get; set; }
        [Required]
        public string Password { get; set; }
        [Required]
        public string SerialNumber { get; set; }
        public bool IsActive { get; set; } = true;

        // Location properties
        [Required]
        public string LocationId { get; set; }
        [Required]
        public string LocationName { get; set; }
        public bool IsDefault { get; set; } = true;
        public string FilterCondition { get; set; }

        // Device parameters - specific known fields
        public string DeviceModel { get; set; }
        public string FirmwareVersion { get; set; }
        public string ScanRate { get; set; }
        public string Timeout { get; set; }
        public string ZFPLabServerAddress { get; set; }
        public string MaxBatchSize { get; set; }

        // Add any other common parameters you expect to receive

        /// <summary>
        /// Converts the flattened DTO to the original DeviceConfiguration model
        /// </summary>
        public DeviceConfiguration ToDeviceConfiguration()
        {
            var config = new DeviceConfiguration
            {
                Id = this.Id,
                IPAddress = this.IPAddress,
                Port = this.Port,
                Password = this.Password,
                SerialNumber = this.SerialNumber,
                IsActive = this.IsActive,
                CreatedAt = DateTime.UtcNow
            };

            // Add the location
            var location = new LocationMapping
            {
                LocationId = this.LocationId,
                Name = this.LocationName,
                IsDefault = this.IsDefault,
                FilterCondition = this.FilterCondition,
                IsActive = true
            };
            config.Locations.Add(location);

            // Add the parameters
            if (!string.IsNullOrEmpty(DeviceModel))
                config.Parameters["DeviceModel"] = DeviceModel;

            if (!string.IsNullOrEmpty(FirmwareVersion))
                config.Parameters["FirmwareVersion"] = FirmwareVersion;

            if (!string.IsNullOrEmpty(ScanRate))
                config.Parameters["ScanRate"] = ScanRate;

            if (!string.IsNullOrEmpty(Timeout))
                config.Parameters["Timeout"] = Timeout;

            if (!string.IsNullOrEmpty(ZFPLabServerAddress))
                config.Parameters["ZFPLabServerAddress"] = ZFPLabServerAddress;

            if (!string.IsNullOrEmpty(MaxBatchSize))
                config.Parameters["MaxBatchSize"] = MaxBatchSize;

            return config;
        }
    }
}