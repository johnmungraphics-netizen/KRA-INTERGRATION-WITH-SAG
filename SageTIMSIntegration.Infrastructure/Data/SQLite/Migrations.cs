using System;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace SageTIMSIntegration.Infrastructure.Data.SQLite.Migrations
{
    public class FlattenDeviceConfigurationMigration
    {
        private readonly string _connectionString;
        private readonly ILogger _logger;

        public FlattenDeviceConfigurationMigration(string connectionString, ILogger logger)
        {
            _connectionString = connectionString;
            _logger = logger;
        }

        public async Task Migrate()
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            _logger.LogInformation("Starting migration to flattened device configuration schema");

            await connection.ExecuteAsync("BEGIN TRANSACTION");

            try
            {
                // Step 1: Check if old tables exist
                bool hasOldTables = false;
                bool hasNewTable = false;

                using (var checkCommand = new SqliteCommand(
                    "SELECT name FROM sqlite_master WHERE type='table' AND name IN ('DeviceConfiguration_Old', 'LocationMapping', 'DeviceParameter', 'DeviceConfiguration')",
                    connection))
                {
                    using var reader = await checkCommand.ExecuteReaderAsync();
                    while (await reader.ReadAsync())
                    {
                        string tableName = reader.GetString(0);
                        if (tableName == "DeviceConfiguration")
                            hasNewTable = true;
                        else
                            hasOldTables = true;
                    }
                }

                if (!hasOldTables)
                {
                    _logger.LogInformation("No old tables found, skipping migration");
                    await connection.ExecuteAsync("COMMIT");
                    return;
                }

                // Step 2: Create the new flattened table if it doesn't exist
                if (!hasNewTable)
                {
                    _logger.LogInformation("Creating new DeviceConfiguration table");
                    using var createCommand = new SqliteCommand(@"
                        CREATE TABLE DeviceConfiguration (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            IPAddress TEXT NOT NULL,
                            Port INTEGER NOT NULL,
                            Password TEXT NOT NULL,
                            SerialNumber TEXT NOT NULL UNIQUE,
                            IsActive INTEGER NOT NULL DEFAULT 1,
                            CreatedAt TEXT NOT NULL,
                            
                            -- Location fields
                            LocationId TEXT,
                            LocationName TEXT,
                            IsDefault INTEGER DEFAULT 0,
                            FilterCondition TEXT,
                            
                            -- Common device parameters
                            DeviceModel TEXT,
                            FirmwareVersion TEXT,
                            ScanRate TEXT,
                            Timeout TEXT,
                            ZFPLabServerAddress TEXT,
                            MaxBatchSize TEXT
                        )", connection);
                    await createCommand.ExecuteNonQueryAsync();
                }

                // Step 3: Migrate data from old tables to new format
                _logger.LogInformation("Migrating data from old tables to new format");

                // Get all devices
                var devices = new System.Collections.Generic.List<(int Id, string IPAddress, int Port, string Password, string SerialNumber, bool IsActive, DateTime CreatedAt)>();
                using (var deviceCommand = new SqliteCommand(@"
                    SELECT Id, IPAddress, Port, Password, SerialNumber, IsActive, CreatedAt
                    FROM DeviceConfiguration_Old", connection))
                {
                    using var reader = await deviceCommand.ExecuteReaderAsync();
                    while (await reader.ReadAsync())
                    {
                        devices.Add((
                            reader.GetInt32(0),
                            reader.GetString(1),
                            reader.GetInt32(2),
                            reader.GetString(3),
                            reader.GetString(4),
                            Convert.ToBoolean(reader.GetInt32(5)),
                            DateTime.Parse(reader.GetString(6))
                        ));
                    }
                }

                foreach (var device in devices)
                {
                    // Get device locations
                    var locationMapping = new System.Collections.Generic.List<(string LocationId, string Name, bool IsDefault, string FilterCondition)>();
                    using (var locationCommand = new SqliteCommand(@"
                        SELECT LocationId, Name, IsDefault, FilterCondition
                        FROM LocationMapping
                        WHERE DeviceId = @DeviceId
                        AND IsActive = 1", connection))
                    {
                        locationCommand.Parameters.AddWithValue("@DeviceId", device.Id);
                        using var reader = await locationCommand.ExecuteReaderAsync();
                        while (await reader.ReadAsync())
                        {
                            locationMapping.Add((
                                reader.IsDBNull(0) ? null : reader.GetString(0),
                                reader.IsDBNull(1) ? null : reader.GetString(1),
                                reader.IsDBNull(2) ? false : Convert.ToBoolean(reader.GetInt32(2)),
                                reader.IsDBNull(3) ? null : reader.GetString(3)
                            ));
                        }
                    }

                    // Get device parameters
                    var parameters = new System.Collections.Generic.Dictionary<string, string>();
                    using (var paramCommand = new SqliteCommand(@"
                        SELECT Name, Value
                        FROM DeviceParameter
                        WHERE DeviceId = @DeviceId", connection))
                    {
                        paramCommand.Parameters.AddWithValue("@DeviceId", device.Id);
                        using var reader = await paramCommand.ExecuteReaderAsync();
                        while (await reader.ReadAsync())
                        {
                            parameters[reader.GetString(0)] = reader.IsDBNull(1) ? null : reader.GetString(1);
                        }
                    }

                    // Insert into new flattened table
                    using var insertCommand = new SqliteCommand(@"
                        INSERT INTO DeviceConfiguration (
                            IPAddress, Port, Password, SerialNumber, IsActive, CreatedAt,
                            LocationId, LocationName, IsDefault, FilterCondition,
                            DeviceModel, FirmwareVersion, ScanRate, Timeout, ZFPLabServerAddress, MaxBatchSize
                        ) VALUES (
                            @IPAddress, @Port, @Password, @SerialNumber, @IsActive, @CreatedAt,
                            @LocationId, @LocationName, @IsDefault, @FilterCondition,
                            @DeviceModel, @FirmwareVersion, @ScanRate, @Timeout, @ZFPLabServerAddress, @MaxBatchSize
                        )", connection);

                    insertCommand.Parameters.AddWithValue("@IPAddress", device.IPAddress);
                    insertCommand.Parameters.AddWithValue("@Port", device.Port);
                    insertCommand.Parameters.AddWithValue("@Password", device.Password);
                    insertCommand.Parameters.AddWithValue("@SerialNumber", device.SerialNumber);
                    insertCommand.Parameters.AddWithValue("@IsActive", device.IsActive ? 1 : 0);
                    insertCommand.Parameters.AddWithValue("@CreatedAt", device.CreatedAt.ToString("O"));

                    // Handle location - use first active location
                    var location = locationMapping.FirstOrDefault();
                    insertCommand.Parameters.AddWithValue("@LocationId", (object)location.LocationId ?? DBNull.Value);
                    insertCommand.Parameters.AddWithValue("@LocationName", (object)location.Name ?? DBNull.Value);
                    insertCommand.Parameters.AddWithValue("@IsDefault", location.IsDefault ? 1 : 0);
                    insertCommand.Parameters.AddWithValue("@FilterCondition", (object)location.FilterCondition ?? DBNull.Value);

                    // Handle parameters
                    insertCommand.Parameters.AddWithValue("@DeviceModel",
                        parameters.TryGetValue("DeviceModel", out string deviceModel) ? (object)deviceModel : DBNull.Value);
                    insertCommand.Parameters.AddWithValue("@FirmwareVersion",
                        parameters.TryGetValue("FirmwareVersion", out string firmware) ? (object)firmware : DBNull.Value);
                    insertCommand.Parameters.AddWithValue("@ScanRate",
                        parameters.TryGetValue("ScanRate", out string scanRate) ? (object)scanRate : DBNull.Value);
                    insertCommand.Parameters.AddWithValue("@Timeout",
                        parameters.TryGetValue("Timeout", out string timeout) ? (object)timeout : DBNull.Value);
                    insertCommand.Parameters.AddWithValue("@ZFPLabServerAddress",
                        parameters.TryGetValue("ZFPLabServerAddress", out string serverAddress) ? (object)serverAddress : DBNull.Value);
                    insertCommand.Parameters.AddWithValue("@MaxBatchSize",
                        parameters.TryGetValue("MaxBatchSize", out string batchSize) ? (object)batchSize : DBNull.Value);

                    await insertCommand.ExecuteNonQueryAsync();
                }

                // Step 4: Create index for performance
                using (var indexCommand = new SqliteCommand(@"
                    CREATE INDEX IF NOT EXISTS idx_deviceconfig_serialnumber ON DeviceConfiguration(SerialNumber);", connection))
                {
                    await indexCommand.ExecuteNonQueryAsync();
                }

                // Commit transaction
                await connection.ExecuteAsync("COMMIT");
                _logger.LogInformation("Migration completed successfully");
            }
            catch (Exception ex)
            {
                await connection.ExecuteAsync("ROLLBACK");
                _logger.LogError(ex, "Error during migration");
                throw;
            }
        }
    }
}