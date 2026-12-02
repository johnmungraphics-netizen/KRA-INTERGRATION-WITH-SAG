using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Interfaces;
using System.Text.Json;

namespace SageTIMSIntegration.Infrastructure.Data.SQLite
{
    public class ConfigurationRepository : IConfigurationRepository
    {
        private readonly string _connectionString;
        private readonly ILogger<ConfigurationRepository> _logger;

        public ConfigurationRepository(string connectionString, ILogger<ConfigurationRepository> logger)
        {
            _connectionString = connectionString;
            _logger = logger;
        }

        public async Task EnsureDatabaseCreated()
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                await connection.OpenAsync();

                // Check if DeviceConfiguration table exists
                var tableExists = false;
                using (var checkCmd = new SqliteCommand(
                    "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='DeviceConfiguration'",
                    connection))
                {
                    var result = await checkCmd.ExecuteScalarAsync();
                    tableExists = Convert.ToInt32(result) > 0;
                }

                if (!tableExists)
                {
                    _logger.LogWarning("The DeviceConfiguration table does not exist. Database may not be properly initialized.");
                    throw new InvalidOperationException("Database is not properly initialized. Please run SqliteInitializer first.");
                }

                _logger.LogInformation("Database structure verified");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error verifying database structure");
                throw;
            }
        }

        public async Task<List<DeviceConfiguration>> GetDeviceConfigurations()
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            var devices = new List<DeviceConfiguration>();

            // Get all devices
            const string deviceSql = @"
                SELECT 
                    Id,
                    IPAddress,
                    Port,
                    Password,
                    SerialNumber,
                    DeviceModel,
                    IsActive,
                    CreatedAt
                FROM DeviceConfiguration";

            using (var deviceCommand = new SqliteCommand(deviceSql, connection))
            using (var deviceReader = await deviceCommand.ExecuteReaderAsync())
            {
                while (await deviceReader.ReadAsync())
                {
                    var device = new DeviceConfiguration
                    {
                        Id = deviceReader.GetInt32(0),
                        IPAddress = deviceReader.GetString(1),
                        Port = deviceReader.GetInt32(2),
                        Password = deviceReader.GetString(3),
                        SerialNumber = deviceReader.GetString(4),
                        Parameters = new Dictionary<string, string>(),
                        Locations = new List<LocationMapping>(),
                        IsActive = Convert.ToBoolean(deviceReader.GetInt32(6)),
                        CreatedAt = DateTime.Parse(deviceReader.GetString(7))
                    };

                    // Add device model to parameters if not null
                    if (!deviceReader.IsDBNull(5))
                    {
                        device.Parameters["DeviceModel"] = deviceReader.GetString(5);
                    }

                    devices.Add(device);
                }
            }

            // Get locations for each device
            foreach (var device in devices)
            {
                const string locationSql = @"
                    SELECT 
                        Id,
                        LocationId,
                        Name,
                        IsDefault,
                        IsActive,
                        FilterCondition
                    FROM LocationMapping
                    WHERE DeviceId = @DeviceId";

                using var locationCommand = new SqliteCommand(locationSql, connection);
                locationCommand.Parameters.AddWithValue("@DeviceId", device.Id);

                using var locationReader = await locationCommand.ExecuteReaderAsync();
                while (await locationReader.ReadAsync())
                {
                    var location = new LocationMapping
                    {
                        Id = locationReader.GetInt32(0),
                        DeviceId = device.Id,
                        LocationId = locationReader.GetString(1),
                        Name = locationReader.GetString(2),
                        IsDefault = Convert.ToBoolean(locationReader.GetInt32(3)),
                        IsActive = Convert.ToBoolean(locationReader.GetInt32(4)),
                        FilterCondition = locationReader.IsDBNull(5) ? null : locationReader.GetString(5)
                    };

                    device.Locations.Add(location);
                }
            }

            // Get parameters for each device
            foreach (var device in devices)
            {
                const string paramSql = @"
                    SELECT 
                        Name,
                        Value
                    FROM DeviceParameters
                    WHERE DeviceId = @DeviceId";

                using var paramCommand = new SqliteCommand(paramSql, connection);
                paramCommand.Parameters.AddWithValue("@DeviceId", device.Id);

                using var paramReader = await paramCommand.ExecuteReaderAsync();
                while (await paramReader.ReadAsync())
                {
                    var name = paramReader.GetString(0);
                    var value = paramReader.IsDBNull(1) ? null : paramReader.GetString(1);

                    if (!string.IsNullOrEmpty(value))
                    {
                        device.Parameters[name] = value;
                    }
                }
            }

            return devices;
        }

        public async Task SaveDeviceConfiguration(DeviceConfiguration config)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            await connection.ExecuteAsync("BEGIN TRANSACTION");

            try
            {
                // Insert or update the device configuration
                if (config.Id > 0)
                {
                    // Update existing device
                    const string updateSql = @"
                        UPDATE DeviceConfiguration SET
                            IPAddress = @IPAddress,
                            Port = @Port,
                            Password = @Password,
                            SerialNumber = @SerialNumber,
                            DeviceModel = @DeviceModel,
                            IsActive = @IsActive,
                            UpdatedAt = @UpdatedAt
                        WHERE Id = @Id";

                    using var updateCommand = new SqliteCommand(updateSql, connection);
                    updateCommand.Parameters.AddWithValue("@Id", config.Id);
                    updateCommand.Parameters.AddWithValue("@IPAddress", config.IPAddress);
                    updateCommand.Parameters.AddWithValue("@Port", config.Port);
                    updateCommand.Parameters.AddWithValue("@Password", config.Password);
                    updateCommand.Parameters.AddWithValue("@SerialNumber", config.SerialNumber);
                    updateCommand.Parameters.AddWithValue("@DeviceModel", config.Parameters.ContainsKey("DeviceModel") ? config.Parameters["DeviceModel"] : DBNull.Value);
                    updateCommand.Parameters.AddWithValue("@IsActive", config.IsActive ? 1 : 0);
                    updateCommand.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow.ToString("O"));

                    await updateCommand.ExecuteNonQueryAsync();
                }
                else
                {
                    // Insert new device
                    const string insertSql = @"
                        INSERT INTO DeviceConfiguration (
                            IPAddress, Port, Password, SerialNumber, DeviceModel, IsActive, CreatedAt, UpdatedAt
                        ) VALUES (
                            @IPAddress, @Port, @Password, @SerialNumber, @DeviceModel, @IsActive, @CreatedAt, @UpdatedAt
                        );
                        SELECT last_insert_rowid();";

                    using var insertCommand = new SqliteCommand(insertSql, connection);
                    insertCommand.Parameters.AddWithValue("@IPAddress", config.IPAddress);
                    insertCommand.Parameters.AddWithValue("@Port", config.Port);
                    insertCommand.Parameters.AddWithValue("@Password", config.Password);
                    insertCommand.Parameters.AddWithValue("@SerialNumber", config.SerialNumber);
                    insertCommand.Parameters.AddWithValue("@DeviceModel", config.Parameters.ContainsKey("DeviceModel") ? config.Parameters["DeviceModel"] : DBNull.Value);
                    insertCommand.Parameters.AddWithValue("@IsActive", config.IsActive ? 1 : 0);
                    insertCommand.Parameters.AddWithValue("@CreatedAt", DateTime.UtcNow.ToString("O"));
                    insertCommand.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow.ToString("O"));

                    config.Id = Convert.ToInt32(await insertCommand.ExecuteScalarAsync());
                }

                // Delete existing locations for this device
                const string deleteLocationsSql = "DELETE FROM LocationMapping WHERE DeviceId = @DeviceId";
                using (var deleteCommand = new SqliteCommand(deleteLocationsSql, connection))
                {
                    deleteCommand.Parameters.AddWithValue("@DeviceId", config.Id);
                    await deleteCommand.ExecuteNonQueryAsync();
                }

                // Insert new locations
                if (config.Locations != null && config.Locations.Count > 0)
                {
                    foreach (var location in config.Locations)
                    {
                        const string insertLocationSql = @"
                            INSERT INTO LocationMapping (
                                DeviceId, LocationId, Name, IsDefault, IsActive, FilterCondition, CreatedAt, UpdatedAt
                            ) VALUES (
                                @DeviceId, @LocationId, @Name, @IsDefault, @IsActive, @FilterCondition, @CreatedAt, @UpdatedAt
                            )";

                        using var insertCommand = new SqliteCommand(insertLocationSql, connection);
                        insertCommand.Parameters.AddWithValue("@DeviceId", config.Id);
                        insertCommand.Parameters.AddWithValue("@LocationId", location.LocationId);
                        insertCommand.Parameters.AddWithValue("@Name", location.Name);
                        insertCommand.Parameters.AddWithValue("@IsDefault", location.IsDefault ? 1 : 0);
                        insertCommand.Parameters.AddWithValue("@IsActive", location.IsActive ? 1 : 0);
                        insertCommand.Parameters.AddWithValue("@FilterCondition", location.FilterCondition as object ?? DBNull.Value);
                        insertCommand.Parameters.AddWithValue("@CreatedAt", DateTime.UtcNow.ToString("O"));
                        insertCommand.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow.ToString("O"));

                        await insertCommand.ExecuteNonQueryAsync();
                    }
                }

                // Delete existing parameters for this device
                const string deleteParamsSql = "DELETE FROM DeviceParameters WHERE DeviceId = @DeviceId";
                using (var deleteCommand = new SqliteCommand(deleteParamsSql, connection))
                {
                    deleteCommand.Parameters.AddWithValue("@DeviceId", config.Id);
                    await deleteCommand.ExecuteNonQueryAsync();
                }

                // Insert new parameters (skip DeviceModel, it's stored in the main table)
                if (config.Parameters != null && config.Parameters.Count > 0)
                {
                    foreach (var param in config.Parameters.Where(p => p.Key != "DeviceModel"))
                    {
                        const string insertParamSql = @"
                            INSERT INTO DeviceParameters (
                                DeviceId, Name, Value, Description, IsRequired, CreatedAt, UpdatedAt
                            ) VALUES (
                                @DeviceId, @Name, @Value, @Description, @IsRequired, @CreatedAt, @UpdatedAt
                            )";

                        using var insertCommand = new SqliteCommand(insertParamSql, connection);
                        insertCommand.Parameters.AddWithValue("@DeviceId", config.Id);
                        insertCommand.Parameters.AddWithValue("@Name", param.Key);
                        insertCommand.Parameters.AddWithValue("@Value", param.Value);
                        insertCommand.Parameters.AddWithValue("@Description", $"Parameter for {param.Key}");
                        insertCommand.Parameters.AddWithValue("@IsRequired", 0);
                        insertCommand.Parameters.AddWithValue("@CreatedAt", DateTime.UtcNow.ToString("O"));
                        insertCommand.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow.ToString("O"));

                        await insertCommand.ExecuteNonQueryAsync();
                    }
                }

                await connection.ExecuteAsync("COMMIT");
            }
            catch (Exception ex)
            {
                await connection.ExecuteAsync("ROLLBACK");
                _logger.LogError(ex, "Error saving device configuration");
                throw;
            }
        }

        public async Task<DeviceConfiguration> GetDeviceConfigurationById(int id)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                SELECT 
                    Id,
                    IPAddress,
                    Port,
                    Password,
                    SerialNumber,
                    DeviceModel,
                    IsActive,
                    CreatedAt
                FROM DeviceConfiguration
                WHERE Id = @Id";

            using var command = new SqliteCommand(sql, connection);
            command.Parameters.AddWithValue("@Id", id);

            using var reader = await command.ExecuteReaderAsync();

            if (await reader.ReadAsync())
            {
                var device = new DeviceConfiguration
                {
                    Id = reader.GetInt32(0),
                    IPAddress = reader.GetString(1),
                    Port = reader.GetInt32(2),
                    Password = reader.GetString(3),
                    SerialNumber = reader.GetString(4),
                    Parameters = new Dictionary<string, string>(),
                    Locations = new List<LocationMapping>(),
                    IsActive = Convert.ToBoolean(reader.GetInt32(6)),
                    CreatedAt = DateTime.Parse(reader.GetString(7))
                };

                // Add device model to parameters if not null
                if (!reader.IsDBNull(5))
                {
                    device.Parameters["DeviceModel"] = reader.GetString(5);
                }

                // Get locations
                const string locationSql = @"
                    SELECT 
                        Id,
                        LocationId,
                        Name,
                        IsDefault,
                        IsActive,
                        FilterCondition
                    FROM LocationMapping
                    WHERE DeviceId = @DeviceId";

                using var locationCommand = new SqliteCommand(locationSql, connection);
                locationCommand.Parameters.AddWithValue("@DeviceId", device.Id);

                using var locationReader = await locationCommand.ExecuteReaderAsync();
                while (await locationReader.ReadAsync())
                {
                    var location = new LocationMapping
                    {
                        Id = locationReader.GetInt32(0),
                        DeviceId = device.Id,
                        LocationId = locationReader.GetString(1),
                        Name = locationReader.GetString(2),
                        IsDefault = Convert.ToBoolean(locationReader.GetInt32(3)),
                        IsActive = Convert.ToBoolean(locationReader.GetInt32(4)),
                        FilterCondition = locationReader.IsDBNull(5) ? null : locationReader.GetString(5)
                    };

                    device.Locations.Add(location);
                }

                // Get parameters
                const string paramSql = @"
                    SELECT 
                        Name,
                        Value
                    FROM DeviceParameters
                    WHERE DeviceId = @DeviceId";

                using var paramCommand = new SqliteCommand(paramSql, connection);
                paramCommand.Parameters.AddWithValue("@DeviceId", device.Id);

                using var paramReader = await paramCommand.ExecuteReaderAsync();
                while (await paramReader.ReadAsync())
                {
                    var name = paramReader.GetString(0);
                    var value = paramReader.IsDBNull(1) ? null : paramReader.GetString(1);

                    if (!string.IsNullOrEmpty(value))
                    {
                        device.Parameters[name] = value;
                    }
                }

                return device;
            }

            return null;
        }

        public async Task<DeviceConfiguration> GetDeviceConfigurationBySerialNumber(string serialNumber)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                SELECT 
                    Id,
                    IPAddress,
                    Port,
                    Password,
                    SerialNumber,
                    DeviceModel,
                    IsActive,
                    CreatedAt
                FROM DeviceConfiguration
                WHERE SerialNumber = @SerialNumber";

            using var command = new SqliteCommand(sql, connection);
            command.Parameters.AddWithValue("@SerialNumber", serialNumber);

            using var reader = await command.ExecuteReaderAsync();

            if (await reader.ReadAsync())
            {
                var device = new DeviceConfiguration
                {
                    Id = reader.GetInt32(0),
                    IPAddress = reader.GetString(1),
                    Port = reader.GetInt32(2),
                    Password = reader.GetString(3),
                    SerialNumber = reader.GetString(4),
                    Parameters = new Dictionary<string, string>(),
                    Locations = new List<LocationMapping>(),
                    IsActive = Convert.ToBoolean(reader.GetInt32(6)),
                    CreatedAt = DateTime.Parse(reader.GetString(7))
                };

                // Add device model to parameters if not null
                if (!reader.IsDBNull(5))
                {
                    device.Parameters["DeviceModel"] = reader.GetString(5);
                }

                // Get locations
                const string locationSql = @"
                    SELECT 
                        Id,
                        LocationId,
                        Name,
                        IsDefault,
                        IsActive,
                        FilterCondition
                    FROM LocationMapping
                    WHERE DeviceId = @DeviceId";

                using var locationCommand = new SqliteCommand(locationSql, connection);
                locationCommand.Parameters.AddWithValue("@DeviceId", device.Id);

                using var locationReader = await locationCommand.ExecuteReaderAsync();
                while (await locationReader.ReadAsync())
                {
                    var location = new LocationMapping
                    {
                        Id = locationReader.GetInt32(0),
                        DeviceId = device.Id,
                        LocationId = locationReader.GetString(1),
                        Name = locationReader.GetString(2),
                        IsDefault = Convert.ToBoolean(locationReader.GetInt32(3)),
                        IsActive = Convert.ToBoolean(locationReader.GetInt32(4)),
                        FilterCondition = locationReader.IsDBNull(5) ? null : locationReader.GetString(5)
                    };

                    device.Locations.Add(location);
                }

                // Get parameters
                const string paramSql = @"
                    SELECT 
                        Name,
                        Value
                    FROM DeviceParameters
                    WHERE DeviceId = @DeviceId";

                using var paramCommand = new SqliteCommand(paramSql, connection);
                paramCommand.Parameters.AddWithValue("@DeviceId", device.Id);

                using var paramReader = await paramCommand.ExecuteReaderAsync();
                while (await paramReader.ReadAsync())
                {
                    var name = paramReader.GetString(0);
                    var value = paramReader.IsDBNull(1) ? null : paramReader.GetString(1);

                    if (!string.IsNullOrEmpty(value))
                    {
                        device.Parameters[name] = value;
                    }
                }

                return device;
            }

            return null;
        }

        public async Task DeleteDeviceConfiguration(int id)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = "DELETE FROM DeviceConfiguration WHERE Id = @Id";

            using var command = new SqliteCommand(sql, connection);
            command.Parameters.AddWithValue("@Id", id);
            await command.ExecuteNonQueryAsync();
        }

        public async Task ToggleDeviceStatus(int id, bool isActive)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                UPDATE DeviceConfiguration
                SET IsActive = @IsActive
                WHERE Id = @Id";

            using var command = new SqliteCommand(sql, connection);
            command.Parameters.AddWithValue("@Id", id);
            command.Parameters.AddWithValue("@IsActive", isActive ? 1 : 0);

            await command.ExecuteNonQueryAsync();
        }

        public async Task VacuumDatabase()
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                await connection.OpenAsync();

                using var command = connection.CreateCommand();
                command.CommandText = "VACUUM";
                await command.ExecuteNonQueryAsync();
                _logger.LogInformation("Database vacuum completed");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error performing database vacuum");
                throw;
            }
        }

        public async Task<long> GetDatabaseSize()
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                await connection.OpenAsync();

                using var command = connection.CreateCommand();
                command.CommandText = @"
                    SELECT page_count * page_size as size 
                    FROM pragma_page_count(), pragma_page_size()";

                var result = await command.ExecuteScalarAsync();
                return Convert.ToInt64(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting database size");
                throw;
            }
        }

        public async Task<SystemSettings> GetSystemSettings()
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            var settings = new SystemSettings
            {
                DeviceDefaults = new Dictionary<string, string>()
            };

            // Get all settings from the Key-Value table
            const string sql = @"SELECT Key, Value, DataType FROM SystemSettings";

            using var command = new SqliteCommand(sql, connection);
            using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                var key = reader.GetString(0);
                var value = reader.IsDBNull(1) ? null : reader.GetString(1);
                var dataType = reader.GetString(2);

                if (string.IsNullOrEmpty(value))
                    continue;

                // Map each setting to its property in SystemSettings class
                switch (key)
                {
                    // Core settings
                    case "QRCodeBasePath":
                        settings.QRCodeBasePath = value;
                        break;
                    case "PollingIntervalSeconds":
                        settings.PollingIntervalSeconds = Convert.ToInt32(value);
                        break;
                    case "BatchSize":
                        settings.BatchSize = Convert.ToInt32(value);
                        break;
                    case "MaxRetries":
                        settings.MaxRetries = Convert.ToInt32(value);
                        break;
                    case "ProcessingTimeThreshold":
                        settings.ProcessingTimeThreshold = Convert.ToDouble(value);
                        break;
                    case "QueueWarningThreshold":
                        settings.QueueWarningThreshold = Convert.ToInt32(value);
                        break;
                    case "FailureRateThreshold":
                        settings.FailureRateThreshold = Convert.ToDouble(value);
                        break;
                    case "TransactionRetentionDays":
                        settings.TransactionRetentionDays = Convert.ToInt32(value);
                        break;

                    // Database settings
                    case "SageConnectionString":
                        // Store in DeviceDefaults for compatibility
                        settings.DeviceDefaults["SageConnectionString"] = value;
                        break;
                    case "MinimumFiscalizeDate":
                        if (DateTime.TryParse(value, out DateTime date))
                            settings.MinimumFiscalizeDate = date;
                        break;

                    // Monitoring settings
                    case "MonitoringIntervalSeconds":
                        settings.MonitoringIntervalSeconds = Convert.ToInt32(value);
                        break;
                    case "MaintenanceInterval":
                        settings.MaintenanceInterval = Convert.ToInt32(value);
                        break;
                    case "DeviceMonitoringInterval":
                        settings.DeviceMonitoringInterval = Convert.ToInt32(value);
                        break;
                    case "DeviceFailureThreshold":
                        settings.DeviceFailureThreshold = Convert.ToInt32(value);
                        break;
                    case "PendingTransactionWarningThreshold":
                        settings.PendingTransactionWarningThreshold = Convert.ToInt32(value);
                        break;

                    // Storage settings
                    case "QRCodeRetentionDays":
                        settings.QRCodeRetentionDays = Convert.ToInt32(value);
                        break;
                    case "DatabaseSizeWarningThreshold":
                        settings.DatabaseSizeWarningThreshold = Convert.ToInt32(value);
                        break;

                    // Processing settings
                    case "BlockFiscalizingTotalNotMatching":
                        settings.BlockFiscalizingTotalNotMatching = value;
                        break;
                    case "IgnoreSAPDocTotalUseTotalLineTotal":
                        settings.IgnoreSAPDocTotalUseTotalLineTotal = value;
                        break;
                    case "RetryFailedTransactionsHours":
                        settings.RetryFailedTransactionsHours = Convert.ToInt32(value);
                        break;

                    // Testing settings
                    case "SimulateErrors":
                        settings.SimulateErrors = Convert.ToBoolean(value);
                        break;
                    case "SimulatedDelayMs":
                        settings.SimulatedDelayMs = Convert.ToInt32(value);
                        break;
                    case "ErrorProbability":
                        settings.ErrorProbability = Convert.ToDouble(value);
                        break;

                    // Store any other settings in DeviceDefaults
                    default:
                        settings.DeviceDefaults[key] = value;
                        break;
                }
            }

            // Return default settings if none were found
            if (string.IsNullOrEmpty(settings.QRCodeBasePath))
            {
                settings.QRCodeBasePath = "C:\\FBtemp\\QRCodes";
                settings.PollingIntervalSeconds = 5;
                settings.BatchSize = 10;
                settings.MaxRetries = 3;
                settings.ProcessingTimeThreshold = 5000;
                settings.QueueWarningThreshold = 100;
                settings.FailureRateThreshold = 0.1;
                settings.TransactionRetentionDays = 90;
                settings.MonitoringIntervalSeconds = 60;
                settings.DeviceDefaults = new Dictionary<string, string>();
            }

            return settings;
        }

        public async Task SaveSystemSettings(SystemSettings settings)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            await connection.ExecuteAsync("BEGIN TRANSACTION");

            try
            {
                // Helper function to update or insert a setting
                async Task UpsertSetting(string key, string value, string description, string category, bool isRequired, string dataType)
                {
                    const string checkSql = "SELECT COUNT(*) FROM SystemSettings WHERE Key = @Key";
                    using var checkCmd = new SqliteCommand(checkSql, connection);
                    checkCmd.Parameters.AddWithValue("@Key", key);
                    var exists = Convert.ToInt32(await checkCmd.ExecuteScalarAsync()) > 0;

                    if (exists)
                    {
                        // Update existing setting
                        const string updateSql = @"
                            UPDATE SystemSettings SET
                                Value = @Value,
                                UpdatedAt = @UpdatedAt
                            WHERE Key = @Key";

                        using var updateCmd = new SqliteCommand(updateSql, connection);
                        updateCmd.Parameters.AddWithValue("@Key", key);
                        updateCmd.Parameters.AddWithValue("@Value", value ?? (object)DBNull.Value);
                        updateCmd.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow.ToString("o"));
                        await updateCmd.ExecuteNonQueryAsync();
                    }
                    else
                    {
                        // Insert new setting
                        const string insertSql = @"
                            INSERT INTO SystemSettings (
                                Key, Value, Description, Category, IsRequired, DataType, CreatedAt, UpdatedAt
                            ) VALUES (
                                @Key, @Value, @Description, @Category, @IsRequired, @DataType, @CreatedAt, @UpdatedAt
                            )";

                        using var insertCmd = new SqliteCommand(insertSql, connection);
                        insertCmd.Parameters.AddWithValue("@Key", key);
                        insertCmd.Parameters.AddWithValue("@Value", value ?? (object)DBNull.Value);
                        insertCmd.Parameters.AddWithValue("@Description", description);
                        insertCmd.Parameters.AddWithValue("@Category", category);
                        insertCmd.Parameters.AddWithValue("@IsRequired", isRequired ? 1 : 0);
                        insertCmd.Parameters.AddWithValue("@DataType", dataType);
                        insertCmd.Parameters.AddWithValue("@CreatedAt", DateTime.UtcNow.ToString("o"));
                        insertCmd.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow.ToString("o"));
                        await insertCmd.ExecuteNonQueryAsync();
                    }
                }

                // Store core settings
                await UpsertSetting("QRCodeBasePath", settings.QRCodeBasePath, "Base path for storing QR codes", "Storage", true, "string");
                await UpsertSetting("PollingIntervalSeconds", settings.PollingIntervalSeconds.ToString(), "Interval in seconds between polling for new transactions", "Performance", true, "int");
                await UpsertSetting("BatchSize", settings.BatchSize.ToString(), "Number of transactions to process in a batch", "Performance", true, "int");
                await UpsertSetting("MaxRetries", settings.MaxRetries.ToString(), "Maximum number of retry attempts for failed transactions", "Error Handling", true, "int");
                await UpsertSetting("ProcessingTimeThreshold", settings.ProcessingTimeThreshold.ToString(), "Warning threshold for transaction processing time (ms)", "Performance", true, "double");
                await UpsertSetting("QueueWarningThreshold", settings.QueueWarningThreshold.ToString(), "Warning threshold for queue size", "Performance", true, "int");
                await UpsertSetting("FailureRateThreshold", settings.FailureRateThreshold.ToString(), "Warning threshold for failure rate (0-1)", "Performance", true, "double");
                await UpsertSetting("TransactionRetentionDays", settings.TransactionRetentionDays.ToString(), "Number of days to retain transaction logs", "Maintenance", true, "int");

                // Database connection settings - store as individual components
                if (settings.DeviceDefaults.TryGetValue("SageServer", out var sageServer))
                {
                    await UpsertSetting("SageServer", sageServer, "SAGE database server name/address", "Database", true, "string");
                }

                if (settings.DeviceDefaults.TryGetValue("SageDatabase", out var sageDatabase))
                {
                    await UpsertSetting("SageDatabase", sageDatabase, "SAGE database name", "Database", true, "string");
                }

                if (settings.DeviceDefaults.TryGetValue("SageUsername", out var sageUsername))
                {
                    await UpsertSetting("SageUsername", sageUsername, "SAGE database username (for SQL Authentication)", "Database", false, "string");
                }

                if (settings.DeviceDefaults.TryGetValue("SagePassword", out var sagePassword))
                {
                    await UpsertSetting("SagePassword", sagePassword, "SAGE database password (for SQL Authentication)", "Database", false, "string");
                }

                if (settings.DeviceDefaults.TryGetValue("SageUseIntegratedSecurity", out var sageIntegratedSecurity))
                {
                    await UpsertSetting("SageUseIntegratedSecurity", sageIntegratedSecurity, "Use Windows Authentication for SAGE database", "Database", true, "bool");
                }

                if (settings.DeviceDefaults.TryGetValue("SageConnectionTimeout", out var sageTimeout))
                {
                    await UpsertSetting("SageConnectionTimeout", sageTimeout, "Connection timeout in seconds for SAGE database", "Database", false, "int");
                }

                // For backward compatibility
                if (settings.DeviceDefaults.TryGetValue("SageConnectionString", out var sageConnStr))
                {
                    await UpsertSetting("SageConnectionString", sageConnStr, "Full connection string for SAGE database (legacy)", "Database", false, "string");
                }

                if (settings.MinimumFiscalizeDate != default)
                {
                    await UpsertSetting("MinimumFiscalizeDate", settings.MinimumFiscalizeDate.ToString("yyyy-MM-dd"), "Minimum date for fiscalizing transactions", "SAGE", true, "date");
                }

                // Monitoring settings
                await UpsertSetting("MonitoringIntervalSeconds", settings.MonitoringIntervalSeconds.ToString(), "Interval in seconds for monitoring", "Monitoring", true, "int");
                await UpsertSetting("MaintenanceInterval", settings.MaintenanceInterval.ToString(), "Interval in seconds for maintenance tasks", "Maintenance", true, "int");
                await UpsertSetting("DeviceMonitoringInterval", settings.DeviceMonitoringInterval.ToString(), "Interval in seconds for device monitoring", "Monitoring", true, "int");
                await UpsertSetting("DeviceFailureThreshold", settings.DeviceFailureThreshold.ToString(), "Threshold for consecutive device failures", "Monitoring", true, "int");
                await UpsertSetting("PendingTransactionWarningThreshold", settings.PendingTransactionWarningThreshold.ToString(), "Warning threshold for pending transactions", "Monitoring", true, "int");

                // Storage settings
                await UpsertSetting("QRCodeRetentionDays", settings.QRCodeRetentionDays.ToString(), "Number of days to retain QR codes", "Storage", true, "int");
                await UpsertSetting("DatabaseSizeWarningThreshold", settings.DatabaseSizeWarningThreshold.ToString(), "Warning threshold for database size (bytes)", "Monitoring", true, "int");

                // Processing settings
                if (!string.IsNullOrEmpty(settings.BlockFiscalizingTotalNotMatching))
                {
                    await UpsertSetting("BlockFiscalizingTotalNotMatching", settings.BlockFiscalizingTotalNotMatching, "Block fiscalizing if totals don't match", "Validation", false, "string");
                }

                if (!string.IsNullOrEmpty(settings.IgnoreSAPDocTotalUseTotalLineTotal))
                {
                    await UpsertSetting("IgnoreSAPDocTotalUseTotalLineTotal", settings.IgnoreSAPDocTotalUseTotalLineTotal, "Ignore SAP doc total and use line total instead", "Processing", false, "string");
                }

                await UpsertSetting("RetryFailedTransactionsHours", settings.RetryFailedTransactionsHours.ToString(), "Hours to wait before retrying failed transactions", "Error Handling", false, "int");

                // Testing settings
                await UpsertSetting("SimulateErrors", settings.SimulateErrors.ToString(), "Enable error simulation for testing", "Testing", false, "bool");
                await UpsertSetting("SimulatedDelayMs", settings.SimulatedDelayMs.ToString(), "Simulated processing delay in milliseconds", "Testing", false, "int");
                await UpsertSetting("ErrorProbability", settings.ErrorProbability.ToString(), "Probability of simulated errors (0-1)", "Testing", false, "double");

                // Store any remaining device defaults
                if (settings.DeviceDefaults != null)
                {
                    foreach (var kvp in settings.DeviceDefaults)
                    {
                        // Skip SageConnectionString as it's already handled
                        if (kvp.Key == "SageConnectionString" ||
                            kvp.Key == "SageServer" ||
                            kvp.Key == "SageDatabase" ||
                            kvp.Key == "SageUsername" ||
                            kvp.Key == "SagePassword" ||
                            kvp.Key == "SageUseIntegratedSecurity" ||
                            kvp.Key == "SageConnectionTimeout")
                            continue;

                        await UpsertSetting(kvp.Key, kvp.Value, $"Custom setting for {kvp.Key}", "Custom", false, "string");
                    }
                }

                await connection.ExecuteAsync("COMMIT");
            }
            catch (Exception ex)
            {
                await connection.ExecuteAsync("ROLLBACK");
                _logger.LogError(ex, "Error saving system settings");
                throw;
            }
        }

        public async Task<Dictionary<string, string>> GetHSCodeMappings()
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = "SELECT MappingsJson FROM HSCodeMappings WHERE Id = 1";

            using var command = new SqliteCommand(sql, connection);
            var result = await command.ExecuteScalarAsync();

            if (result != null)
            {
                return JsonSerializer.Deserialize<Dictionary<string, string>>((string)result);
            }

            return new Dictionary<string, string>();
        }

        public async Task SaveHSCodeMappings(Dictionary<string, string> mappings)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                INSERT OR REPLACE INTO HSCodeMappings (
                    Id, MappingsJson, LastUpdated
                ) VALUES (
                    1, @MappingsJson, @LastUpdated
                )";

            using var command = new SqliteCommand(sql, connection);
            command.Parameters.AddWithValue("@MappingsJson",
                JsonSerializer.Serialize(mappings));
            command.Parameters.AddWithValue("@LastUpdated",
                DateTime.UtcNow.ToString("O"));

            await command.ExecuteNonQueryAsync();
        }
    }

    // Extension method to simplify executing commands
    public static class SqliteConnectionExtensions
    {
        public static async Task<int> ExecuteAsync(this SqliteConnection connection, string sql)
        {
            using var command = new SqliteCommand(sql, connection);
            return await command.ExecuteNonQueryAsync();
        }
    }
}