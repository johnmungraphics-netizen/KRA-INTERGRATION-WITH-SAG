using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SageTIMSIntegration.Core.Models.Device;

namespace SageTIMSIntegration.Core.Interfaces
{
    public interface IConfigurationRepository
    {
        /// <summary>
        /// Ensures that the database structure exists and is up to date
        /// </summary>
        Task EnsureDatabaseCreated();

        /// <summary>
        /// Gets all active device configurations
        /// </summary>
        Task<List<DeviceConfiguration>> GetDeviceConfigurations();

        /// <summary>
        /// Gets a specific device configuration by ID
        /// </summary>
        Task<DeviceConfiguration> GetDeviceConfigurationById(int id);

        /// <summary>
        /// Gets a specific device configuration by serial number
        /// </summary>
        Task<DeviceConfiguration> GetDeviceConfigurationBySerialNumber(string serialNumber);

        /// <summary>
        /// Saves a device configuration (creates new or updates existing)
        /// </summary>
        Task SaveDeviceConfiguration(DeviceConfiguration config);

        /// <summary>
        /// Deletes a device configuration by ID
        /// </summary>
        Task DeleteDeviceConfiguration(int id);

        /// <summary>
        /// Toggles the active status of a device
        /// </summary>
        Task ToggleDeviceStatus(int id, bool isActive);

        /// <summary>
        /// Gets the current system settings
        /// </summary>
        Task<SystemSettings> GetSystemSettings();

        /// <summary>
        /// Saves system settings
        /// </summary>
        Task SaveSystemSettings(SystemSettings settings);

        ///// <summary>
        ///// Gets HS Code mappings
        ///// </summary>
        //Task<Dictionary<string, string>> GetHSCodeMappings();

        ///// <summary>
        ///// Saves HS Code mappings
        ///// </summary>
        //Task SaveHSCodeMappings(Dictionary<string, string> mappings);

        /// <summary>
        /// Performs database maintenance to optimize storage
        /// </summary>
        Task VacuumDatabase();

        /// <summary>
        /// Gets the current database file size in bytes
        /// </summary>
        Task<long> GetDatabaseSize();
    }
}