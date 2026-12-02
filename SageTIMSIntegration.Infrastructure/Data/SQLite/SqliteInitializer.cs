using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using System.Collections.Generic;
using Newtonsoft.Json;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;
using SageTIMSIntegration.Core.Models.Alerts;

namespace SageTIMSIntegration.Infrastructure.Data.SQLite
{
    public class SqliteInitializer
    {
        private readonly string _connectionString;
        private readonly ILogger<SqliteInitializer> _logger;

        public SqliteInitializer(string connectionString, ILogger<SqliteInitializer> logger)
        {
            _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task InitializeDatabase()
        {
            _logger.LogInformation("Checking SQLite database...");

            // Ensure directory exists
            string dbPath = new SqliteConnectionStringBuilder(_connectionString).DataSource;
            string directory = Path.GetDirectoryName(dbPath);

            if (!Directory.Exists(directory))
            {
                _logger.LogInformation($"Creating directory {directory}");
                Directory.CreateDirectory(directory);
            }

            // Check if database file exists, if not, create it
            bool newDatabase = !File.Exists(dbPath);

            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            if (newDatabase)
            {
                _logger.LogInformation("Creating new SQLite database...");
                await CreateDatabaseSchema(connection);
                await PopulateDefaultData(connection);
            }
            else
            {
                _logger.LogInformation("SQLite database exists, checking for migrations...");
                await RunMigrations(connection);
            }

            _logger.LogInformation("Database initialization completed successfully");
        }

        private async Task CreateDatabaseSchema(SqliteConnection connection)
        {
            _logger.LogInformation("Creating database schema...");

            using var transaction = connection.BeginTransaction();

            try
            {
                // Create SystemSettings table
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"
                        CREATE TABLE IF NOT EXISTS SystemSettings (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            Key TEXT NOT NULL UNIQUE,
                            Value TEXT,
                            Description TEXT,
                            Category TEXT,
                            IsRequired INTEGER NOT NULL DEFAULT 0,
                            DataType TEXT NOT NULL DEFAULT 'string',
                            CreatedAt TEXT NOT NULL,
                            UpdatedAt TEXT NOT NULL
                        )";
                    await command.ExecuteNonQueryAsync();
                }

                // Create DeviceConfiguration table
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"
                        CREATE TABLE IF NOT EXISTS DeviceConfiguration (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            IPAddress TEXT NOT NULL,
                            Port INTEGER NOT NULL,
                            Password TEXT NOT NULL,
                            SerialNumber TEXT NOT NULL UNIQUE,
                            DeviceModel TEXT,
                            Company TEXT,
                            CompanyPin TEXT,
                            HeadOffice TEXT,
                            PhysicalAddress TEXT,
                            PostalAddress TEXT,
                            ExemptionNo TEXT,
                            IsActive INTEGER NOT NULL DEFAULT 1,
                            CreatedAt TEXT NOT NULL,
                            UpdatedAt TEXT NOT NULL
                        )";
                    await command.ExecuteNonQueryAsync();
                }

                // Create DeviceParameters table
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"
                        CREATE TABLE IF NOT EXISTS DeviceParameters (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            DeviceId INTEGER NOT NULL,
                            Name TEXT NOT NULL,
                            Value TEXT,
                            Description TEXT,
                            IsRequired INTEGER NOT NULL DEFAULT 0,
                            CreatedAt TEXT NOT NULL,
                            UpdatedAt TEXT NOT NULL,
                            FOREIGN KEY (DeviceId) REFERENCES DeviceConfiguration(Id) ON DELETE CASCADE,
                            UNIQUE(DeviceId, Name)
                        )";
                    await command.ExecuteNonQueryAsync();
                }

                // Create LocationMapping table
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"
                        CREATE TABLE IF NOT EXISTS LocationMapping (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            DeviceId INTEGER NOT NULL,
                            LocationId TEXT NOT NULL,
                            Name TEXT NOT NULL,
                            IsDefault INTEGER NOT NULL DEFAULT 0,
                            IsActive INTEGER NOT NULL DEFAULT 1,
                            FilterCondition TEXT,
                            CreatedAt TEXT NOT NULL,
                            UpdatedAt TEXT NOT NULL,
                            FOREIGN KEY (DeviceId) REFERENCES DeviceConfiguration(Id) ON DELETE CASCADE,
                            UNIQUE(DeviceId, LocationId)
                        )";
                    await command.ExecuteNonQueryAsync();
                }

                // Create AlertSettings table
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"
                        CREATE TABLE IF NOT EXISTS AlertSettings (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            AlertType TEXT NOT NULL,
                            Enabled INTEGER NOT NULL DEFAULT 1,
                            Recipients TEXT,
                            ThrottleMinutes INTEGER DEFAULT 30,
                            Severity TEXT NOT NULL DEFAULT 'Warning',
                            CreatedAt TEXT NOT NULL,
                            UpdatedAt TEXT NOT NULL,
                            UNIQUE(AlertType)
                        )";
                    await command.ExecuteNonQueryAsync();
                }

                // Create Alerts table
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"
                        CREATE TABLE IF NOT EXISTS Alerts (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            AlertId TEXT NOT NULL,
                            Title TEXT NOT NULL,
                            Description TEXT NOT NULL,
                            Severity INTEGER NOT NULL,
                            Context TEXT,
                            CreatedAt TEXT NOT NULL,
                            Acknowledged INTEGER NOT NULL DEFAULT 0,
                            AcknowledgedAt TEXT,
                            AcknowledgedBy TEXT
                        )";
                    await command.ExecuteNonQueryAsync();
                }

                // Create TransactionQueue table for tracking processed transactions
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"
                        CREATE TABLE IF NOT EXISTS TransactionQueue (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            DocumentId INTEGER NOT NULL,
                            DocumentNumber TEXT NOT NULL,
                            DocumentType INTEGER NOT NULL,
                            DeviceId TEXT NOT NULL,
                            Data TEXT NOT NULL,
                            Status INTEGER NOT NULL,
                            ErrorMessage TEXT,
                            RetryCount INTEGER NOT NULL DEFAULT 0,
                            CreatedAt TEXT NOT NULL,
                            ProcessedAt TEXT,
                            UpdatedAt TEXT,
                            UNIQUE(DocumentId)
                        )";
                    await command.ExecuteNonQueryAsync();
                }

                // Create UserSettings table for user management
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"
                        CREATE TABLE IF NOT EXISTS UserSettings (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            Username TEXT NOT NULL UNIQUE,
                            PasswordHash TEXT NOT NULL,
                            Salt TEXT NOT NULL,
                            Role TEXT NOT NULL,
                            EmailAddress TEXT,
                            IsActive INTEGER NOT NULL DEFAULT 1,
                            LastLogin TEXT,
                            CreatedAt TEXT NOT NULL,
                            UpdatedAt TEXT NOT NULL
                        )";
                    await command.ExecuteNonQueryAsync();
                }

                // Create HSCodeMappings table for local HS code cache
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"
                        CREATE TABLE IF NOT EXISTS HSCodeMappings (
                            Id INTEGER PRIMARY KEY,
                            MappingsJson TEXT NOT NULL,
                            LastUpdated TEXT NOT NULL
                        )";
                    await command.ExecuteNonQueryAsync();
                }

                // Create indexes
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"
                        CREATE INDEX IF NOT EXISTS idx_systemsettings_key ON SystemSettings(Key);
                        CREATE INDEX IF NOT EXISTS idx_deviceconfiguration_serialnumber ON DeviceConfiguration(SerialNumber);
                        CREATE INDEX IF NOT EXISTS idx_deviceparameters_deviceid ON DeviceParameters(DeviceId);
                        CREATE INDEX IF NOT EXISTS idx_locationmapping_deviceid ON LocationMapping(DeviceId);
                        CREATE INDEX IF NOT EXISTS idx_locationmapping_locationid ON LocationMapping(LocationId);
                        CREATE INDEX IF NOT EXISTS idx_transactionqueue_documentid ON TransactionQueue(DocumentId);
                        CREATE INDEX IF NOT EXISTS idx_transactionqueue_status ON TransactionQueue(Status);
                    ";
                    await command.ExecuteNonQueryAsync();
                }

                // Set database version
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = "PRAGMA user_version = 1;";
                    await command.ExecuteNonQueryAsync();
                }

                transaction.Commit();
                _logger.LogInformation("Database schema created successfully");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating database schema");
                transaction.Rollback();
                throw;
            }
        }

        private async Task PopulateDefaultData(SqliteConnection connection)
        {
            _logger.LogInformation("Populating default data...");

            using var transaction = connection.BeginTransaction();

            try
            {
                string currentDateTime = DateTime.UtcNow.ToString("o");

                // Populate default system settings
                var systemSettings = new Dictionary<string, (string Value, string Description, string Category, bool IsRequired, string DataType)>
                {
                    // Database settings - broken down into individual components
                    { "SageServer", (@"ALEX-HUB", "SAGE database server name or address", "Database", true, "string") },
                    { "SageDatabase", ("cil_18_02", "SAGE database name", "Database", true, "string") },
                    { "SageUseIntegratedSecurity", ("false", "Use Windows Authentication for database connection", "Database", true, "bool") },
                    { "SageTrustServerCertificate", ("true", "Trus Server Certificate", "Database", true, "bool") },
                    { "SageUsername", ("sa", "SQL Server Authentication username (if not using Windows Auth)", "Database", false, "string") },
                    { "SagePassword", ("1234", "SQL Server Authentication password (if not using Windows Auth)", "Database", false, "string") },
                    { "SageConnectionTimeout", ("30", "Database connection timeout in seconds", "Database", false, "int") },
                    
                    // For backward compatibility
                    { "SageConnectionString", (@"Server=.\SQLEXPRESS;Database=cil_18_02;Trusted_Connection=True;MultipleActiveResultSets=true", "Full connection string for SAGE database (legacy)", "Database", false, "string") },
                    
                    // Performance settings
                    { "PollingIntervalSeconds", ("5", "Interval in seconds between polling for new transactions", "Performance", true, "int") },
                    { "BatchSize", ("50", "Number of transactions to process in a batch", "Performance", true, "int") },
                    { "MaxRetries", ("3", "Maximum number of retry attempts for failed transactions", "Error Handling", true, "int") },
                    { "RetryDelaySeconds", ("30", "Delay in seconds between retry attempts", "Error Handling", true, "int") },
                    { "ProcessingTimeThreshold", ("5000", "Warning threshold for transaction processing time (ms)", "Performance", true, "int") },
                    { "QueueWarningThreshold", ("1000", "Warning threshold for queue size", "Performance", true, "int") },
                    { "FailureRateThreshold", ("0.1", "Warning threshold for failure rate (0-1)", "Performance", true, "float") },
                    
                    // QR Code settings
                    { "QRCodeBasePath", ("C:\\FBtemp\\QRCodes", "Base path for storing QR codes", "Storage", true, "string") },
                    { "QRCodeRetentionDays", ("180", "Number of days to retain QR codes", "Storage", true, "int") },
                    
                    // Maintenance settings
                    { "TransactionRetentionDays", ("90", "Number of days to retain transaction logs", "Maintenance", true, "int") },
                    { "DeviceMonitoringInterval", ("60", "Interval in seconds for device monitoring", "Monitoring", true, "int") },
                    { "MaintenanceInterval", ("3600", "Interval in seconds for maintenance tasks", "Maintenance", true, "int") },
                    { "PendingTransactionWarningThreshold", ("100", "Warning threshold for pending transactions", "Monitoring", true, "int") },
                    { "DeviceFailureThreshold", ("3", "Threshold for consecutive device failures", "Monitoring", true, "int") },
                    { "DatabaseSizeWarningThreshold", ("1073741824", "Warning threshold for database size (bytes)", "Monitoring", true, "int") },
                    
                    // Device settings
                    { "ConnectionTimeout", ("30", "Timeout in seconds for device connections", "Device", true, "int") },
                    { "MaxIdleTime", ("300", "Maximum idle time in seconds for device connections", "Device", true, "int") },
                    { "MaxConnections", ("4", "Maximum number of concurrent device connections", "Device", true, "int") },
                    { "DefaultDevicePort", ("8000", "Default port for device connections", "Device", true, "int") },
                    { "DefaultDevicePassword", ("Password", "Default password for device connections", "Device", true, "string") },
                    
                    // SignalR settings
                    { "SignalRHubUrl", ("http://localhost:5000/hubs/fiscal", "URL for SignalR hub", "SignalR", true, "string") },
                    { "SignalRRetryIntervalSeconds", ("5", "Retry interval in seconds for SignalR connections", "SignalR", true, "int") },
                    { "SignalRMaxRetryAttempts", ("10", "Maximum number of retry attempts for SignalR connections", "SignalR", true, "int") },
                    
                    // VAT Rate settings
                    { "StandardVATRate", ("16", "Standard VAT rate percentage", "VAT", true, "float") },
                    
                    // SAGE settings
                    { "MinimumFiscalizeDate", (DateTime.Now.AddDays(-30).ToString("yyyy-MM-dd"), "Minimum date for fiscalizing transactions", "SAGE", true, "date") },
                    
                    // Security settings
                    { "JWTSecretKey", (Guid.NewGuid().ToString(), "Secret key for JWT token generation", "Security", true, "string") },
                    { "JWTExpiryMinutes", ("60", "JWT token expiry time in minutes", "Security", true, "int") },
                    { "PasswordHashIterations", ("10000", "Number of iterations for password hashing", "Security", true, "int") },
                    
                    // Processing settings
                    { "BlockFiscalizingTotalNotMatching", ("false", "Block fiscalizing when totals don't match", "Processing", false, "bool") },
                    { "IgnoreSAPDocTotalUseTotalLineTotal", ("false", "Use line totals instead of document totals", "Processing", false, "bool") },
                    { "RetryFailedTransactionsHours", ("24", "Hours before retrying failed transactions", "Processing", true, "int") },
                    
                    // Testing settings
                    { "SimulateErrors", ("false", "Enable simulation of errors for testing", "Testing", false, "bool") },
                    { "SimulatedDelayMs", ("0", "Simulated processing delay in milliseconds", "Testing", false, "int") },
                    { "ErrorProbability", ("0", "Probability of errors during simulation (0-1)", "Testing", false, "float") }
                };

                foreach (var setting in systemSettings)
                {
                    using var command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = @"
                        INSERT INTO SystemSettings (Key, Value, Description, Category, IsRequired, DataType, CreatedAt, UpdatedAt)
                        VALUES (@Key, @Value, @Description, @Category, @IsRequired, @DataType, @CreatedAt, @UpdatedAt)";

                    command.Parameters.AddWithValue("@Key", setting.Key);
                    command.Parameters.AddWithValue("@Value", setting.Value.Value);
                    command.Parameters.AddWithValue("@Description", setting.Value.Description);
                    command.Parameters.AddWithValue("@Category", setting.Value.Category);
                    command.Parameters.AddWithValue("@IsRequired", setting.Value.IsRequired ? 1 : 0);
                    command.Parameters.AddWithValue("@DataType", setting.Value.DataType);
                    command.Parameters.AddWithValue("@CreatedAt", currentDateTime);
                    command.Parameters.AddWithValue("@UpdatedAt", currentDateTime);

                    await command.ExecuteNonQueryAsync();
                }

                // Create default devices from configuration
                var devices = new[]
                {
                    new
                    {
                        IPAddress = "192.168.1.203",
                        Port = 8000,
                        Password = "Password",
                        SerialNumber = "TREMOL01",
                        DeviceModel = "TremolG03",
                        Company = "Chandaria Industries Limited",
                        CompanyPin = "P000618594N",
                        HeadOffice = "Baba Dogo Rd",
                        PhysicalAddress = "Baba Dogo Road, Nairobi",
                        PostalAddress = "30621-00100, Nairobi",
                        ExemptionNo = "",
                        Locations = new[] { "NAIROBI" }
                    },
                    new
                    {
                        IPAddress = "192.168.1.204",
                        Port = 8000,
                        Password = "Password",
                        SerialNumber = "TREMOL02",
                        DeviceModel = "TremolG03",
                        Company = "Chandaria Industries Limited",
                        CompanyPin = "P000618594N",
                        HeadOffice = "Baba Dogo Rd",
                        PhysicalAddress = "Baba Dogo Road, Nairobi",
                        PostalAddress = "30621-00100, Nairobi",
                        ExemptionNo = "",
                        Locations = new[] { "SHOP" }
                    },
                    new
                    {
                        IPAddress = "192.168.1.205",
                        Port = 8000,
                        Password = "Password",
                        SerialNumber = "TREMOL03",
                        DeviceModel = "TremolG03",
                        Company = "Chandaria Industries Limited",
                        CompanyPin = "P000618594N",
                        HeadOffice = "Baba Dogo Rd",
                        PhysicalAddress = "Baba Dogo Road, Nairobi",
                        PostalAddress = "30621-00100, Nairobi",
                        ExemptionNo = "",
                        Locations = new[] { "MOMBASA", "NAKURU" }
                    },
                    new
                    {
                        IPAddress = "192.168.1.206",
                        Port = 8000,
                        Password = "Password",
                        SerialNumber = "TREMOL04",
                        DeviceModel = "TremolG03",
                        Company = "Chandaria Industries Limited",
                        CompanyPin = "P000618594N",
                        HeadOffice = "Baba Dogo Rd",
                        PhysicalAddress = "Baba Dogo Road, Nairobi",
                        PostalAddress = "30621-00100, Nairobi",
                        ExemptionNo = "",
                        Locations = new[] { "DEFAULT" }
                    }
                };

                // Insert devices
                foreach (var device in devices)
                {
                    using var command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = @"
                        INSERT INTO DeviceConfiguration (
                            IPAddress, Port, Password, SerialNumber, DeviceModel, 
                            Company, CompanyPin, HeadOffice, PhysicalAddress, 
                            PostalAddress, ExemptionNo, IsActive, CreatedAt, UpdatedAt
                        )
                        VALUES (
                            @IPAddress, @Port, @Password, @SerialNumber, @DeviceModel,
                            @Company, @CompanyPin, @HeadOffice, @PhysicalAddress,
                            @PostalAddress, @ExemptionNo, @IsActive, @CreatedAt, @UpdatedAt
                        );
                        SELECT last_insert_rowid();";

                    command.Parameters.AddWithValue("@IPAddress", device.IPAddress);
                    command.Parameters.AddWithValue("@Port", device.Port);
                    command.Parameters.AddWithValue("@Password", device.Password);
                    command.Parameters.AddWithValue("@SerialNumber", device.SerialNumber);
                    command.Parameters.AddWithValue("@DeviceModel", device.DeviceModel);
                    command.Parameters.AddWithValue("@Company", device.Company);
                    command.Parameters.AddWithValue("@CompanyPin", device.CompanyPin);
                    command.Parameters.AddWithValue("@HeadOffice", device.HeadOffice);
                    command.Parameters.AddWithValue("@PhysicalAddress", device.PhysicalAddress);
                    command.Parameters.AddWithValue("@PostalAddress", device.PostalAddress);
                    command.Parameters.AddWithValue("@ExemptionNo", device.ExemptionNo);
                    command.Parameters.AddWithValue("@IsActive", 1);
                    command.Parameters.AddWithValue("@CreatedAt", currentDateTime);
                    command.Parameters.AddWithValue("@UpdatedAt", currentDateTime);

                    long deviceId = (long)await command.ExecuteScalarAsync();

                    // Insert locations for this device
                    foreach (var location in device.Locations)
                    {
                        using var locCommand = connection.CreateCommand();
                        locCommand.Transaction = transaction;
                        locCommand.CommandText = @"
                            INSERT INTO LocationMapping (
                                DeviceId, LocationId, Name, IsDefault, IsActive, CreatedAt, UpdatedAt
                            )
                            VALUES (
                                @DeviceId, @LocationId, @Name, @IsDefault, @IsActive, @CreatedAt, @UpdatedAt
                            )";

                        locCommand.Parameters.AddWithValue("@DeviceId", deviceId);
                        locCommand.Parameters.AddWithValue("@LocationId", location);
                        locCommand.Parameters.AddWithValue("@Name", location);
                        locCommand.Parameters.AddWithValue("@IsDefault", location == "DEFAULT" ? 1 : 0);
                        locCommand.Parameters.AddWithValue("@IsActive", 1);
                        locCommand.Parameters.AddWithValue("@CreatedAt", currentDateTime);
                        locCommand.Parameters.AddWithValue("@UpdatedAt", currentDateTime);

                        await locCommand.ExecuteNonQueryAsync();
                    }

                    // Insert device parameters
                    var parameters = new Dictionary<string, string>
                    {
                        { "ZFPLabServerAddress", "http://localhost:4444/" },
                        { "ScanRate", "100" },
                        { "Timeout", "30000" },
                        { "MaxBatchSize", "50" },
                        { "ItemMethod", "Normal" },
                        { "AllowZeroAmount", "Yes" },
                        { "ForeignCurrencyDB", "No" },
                        { "ApplyRoundOff", "No" },
                        { "CheckCreditNoteDetails", "Yes" },
                        { "LogDetail", "Detailed" },
                        { "QRCodeFolder", "C:\\FBtemp\\QRCodes" }
                    };

                    foreach (var param in parameters)
                    {
                        using var paramCommand = connection.CreateCommand();
                        paramCommand.Transaction = transaction;
                        paramCommand.CommandText = @"
                            INSERT INTO DeviceParameters (
                                DeviceId, Name, Value, Description, IsRequired, CreatedAt, UpdatedAt
                            )
                            VALUES (
                                @DeviceId, @Name, @Value, @Description, @IsRequired, @CreatedAt, @UpdatedAt
                            )";

                        paramCommand.Parameters.AddWithValue("@DeviceId", deviceId);
                        paramCommand.Parameters.AddWithValue("@Name", param.Key);
                        paramCommand.Parameters.AddWithValue("@Value", param.Value);
                        paramCommand.Parameters.AddWithValue("@Description", $"Parameter for {param.Key}");
                        paramCommand.Parameters.AddWithValue("@IsRequired", 0);
                        paramCommand.Parameters.AddWithValue("@CreatedAt", currentDateTime);
                        paramCommand.Parameters.AddWithValue("@UpdatedAt", currentDateTime);

                        await paramCommand.ExecuteNonQueryAsync();
                    }
                }

                // Add default alert settings
                var alertTypes = new[]
                {
                    new { Type = "DeviceOffline", Severity = "Critical" },
                    new { Type = "ProcessingError", Severity = "Warning" },
                    new { Type = "QueueWarning", Severity = "Warning" },
                    new { Type = "SystemError", Severity = "Critical" },
                    new { Type = "PerformanceWarning", Severity = "Warning" }
                };

                foreach (var alert in alertTypes)
                {
                    using var command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = @"
                        INSERT INTO AlertSettings (
                            AlertType, Enabled, Recipients, ThrottleMinutes, Severity, CreatedAt, UpdatedAt
                        )
                        VALUES (
                            @AlertType, @Enabled, @Recipients, @ThrottleMinutes, @Severity, @CreatedAt, @UpdatedAt
                        )";

                    command.Parameters.AddWithValue("@AlertType", alert.Type);
                    command.Parameters.AddWithValue("@Enabled", 1);
                    command.Parameters.AddWithValue("@Recipients", "support@company.com");
                    command.Parameters.AddWithValue("@ThrottleMinutes", 30);
                    command.Parameters.AddWithValue("@Severity", alert.Severity);
                    command.Parameters.AddWithValue("@CreatedAt", currentDateTime);
                    command.Parameters.AddWithValue("@UpdatedAt", currentDateTime);

                    await command.ExecuteNonQueryAsync();
                }

                // Add default admin user
                using var userCommand = connection.CreateCommand();
                userCommand.Transaction = transaction;
                userCommand.CommandText = @"
                    INSERT INTO UserSettings (
                        Username, PasswordHash, Salt, Role, EmailAddress, IsActive, CreatedAt, UpdatedAt
                    )
                    VALUES (
                        @Username, @PasswordHash, @Salt, @Role, @EmailAddress, @IsActive, @CreatedAt, @UpdatedAt
                    )";

                // Create a secure random salt and hash the default password
                var salt = Guid.NewGuid().ToString("N");
                var passwordHash = ComputePasswordHash("Admin@123", salt);

                userCommand.Parameters.AddWithValue("@Username", "admin");
                userCommand.Parameters.AddWithValue("@PasswordHash", passwordHash);
                userCommand.Parameters.AddWithValue("@Salt", salt);
                userCommand.Parameters.AddWithValue("@Role", "Administrator");
                userCommand.Parameters.AddWithValue("@EmailAddress", "admin@example.com");
                userCommand.Parameters.AddWithValue("@IsActive", 1);
                userCommand.Parameters.AddWithValue("@CreatedAt", currentDateTime);
                userCommand.Parameters.AddWithValue("@UpdatedAt", currentDateTime);

                await userCommand.ExecuteNonQueryAsync();

                transaction.Commit();
                _logger.LogInformation("Default data populated successfully");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error populating default data");
                transaction.Rollback();
                throw;
            }
        }

        private async Task RunMigrations(SqliteConnection connection)
        {
            _logger.LogInformation("Running migrations...");

            // Get current database version
            int currentVersion = 0;

            try
            {
                using var versionCommand = connection.CreateCommand();
                versionCommand.CommandText = "PRAGMA user_version;";
                var result = await versionCommand.ExecuteScalarAsync();
                currentVersion = Convert.ToInt32(result);
            }
            catch
            {
                // If there's an error, assume version 0
                currentVersion = 0;
            }

            _logger.LogInformation($"Current database version: {currentVersion}");

            // Run migrations based on current version
            using var transaction = connection.BeginTransaction();

            try
            {
                // Migration 1: Basic schema changes
                if (currentVersion < 1)
                {
                    _logger.LogInformation("Running migration 1...");

                    // Example: Add IsEncrypted column to SystemSettings if it doesn't exist
                    try
                    {
                        // Check if column exists before adding
                        var tableInfo = await GetTableInfo(connection, "SystemSettings");
                        if (!tableInfo.Contains("IsEncrypted"))
                        {
                            using var command = connection.CreateCommand();
                            command.Transaction = transaction;
                            command.CommandText = "ALTER TABLE SystemSettings ADD COLUMN IsEncrypted INTEGER NOT NULL DEFAULT 0;";
                            await command.ExecuteNonQueryAsync();
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Error adding column IsEncrypted to SystemSettings (may already exist)");
                    }

                    // Update version
                    using var versionCommand = connection.CreateCommand();
                    versionCommand.Transaction = transaction;
                    versionCommand.CommandText = "PRAGMA user_version = 1;";
                    await versionCommand.ExecuteNonQueryAsync();

                    currentVersion = 1;
                }

                // Migration 2: Check for missing tables
                if (currentVersion < 2)
                {
                    _logger.LogInformation("Running migration 2: Checking for missing tables...");

                    var tables = await GetTables(connection);

                    // Check and create TransactionQueue table if it doesn't exist
                    if (!tables.Contains("TransactionQueue"))
                    {
                        using var command = connection.CreateCommand();
                        command.Transaction = transaction;
                        command.CommandText = @"
                            CREATE TABLE IF NOT EXISTS TransactionQueue (
                                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                                DocumentId INTEGER NOT NULL,
                                DocumentNumber TEXT NOT NULL,
                                DocumentType INTEGER NOT NULL,
                                DeviceId TEXT NOT NULL,
                                Data TEXT NOT NULL,
                                Status INTEGER NOT NULL,
                                ErrorMessage TEXT,
                                RetryCount INTEGER NOT NULL DEFAULT 0,
                                CreatedAt TEXT NOT NULL,
                                ProcessedAt TEXT,
                                UpdatedAt TEXT,
                                UNIQUE(DocumentId)
                            )";
                        await command.ExecuteNonQueryAsync();

                        // Create index
                        using var indexCommand = connection.CreateCommand();
                        indexCommand.Transaction = transaction;
                        indexCommand.CommandText = @"
                            CREATE INDEX IF NOT EXISTS idx_transactionqueue_documentid ON TransactionQueue(DocumentId);
                            CREATE INDEX IF NOT EXISTS idx_transactionqueue_status ON TransactionQueue(Status);";
                        await indexCommand.ExecuteNonQueryAsync();
                    }

                    // Check and create Alerts table if it doesn't exist
                    if (!tables.Contains("Alerts"))
                    {
                        using var command = connection.CreateCommand();
                        command.Transaction = transaction;
                        command.CommandText = @"
                            CREATE TABLE IF NOT EXISTS Alerts (
                                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                                AlertId TEXT NOT NULL,
                                Title TEXT NOT NULL,
                                Description TEXT NOT NULL,
                                Severity INTEGER NOT NULL,
                                Context TEXT,
                                CreatedAt TEXT NOT NULL,
                                Acknowledged INTEGER NOT NULL DEFAULT 0,
                                AcknowledgedAt TEXT,
                                AcknowledgedBy TEXT
                            )";
                        await command.ExecuteNonQueryAsync();
                    }

                    // Update version
                    using var versionCommand = connection.CreateCommand();
                    versionCommand.Transaction = transaction;
                    versionCommand.CommandText = "PRAGMA user_version = 2;";
                    await versionCommand.ExecuteNonQueryAsync();
                }

                // Add FilterCondition column to LocationMapping if needed
                if (currentVersion < 3)
                {
                    _logger.LogInformation("Running migration 3: Adding FilterCondition to LocationMapping...");

                    try
                    {
                        var tableInfo = await GetTableInfo(connection, "LocationMapping");
                        if (!tableInfo.Contains("FilterCondition"))
                        {
                            using var command = connection.CreateCommand();
                            command.Transaction = transaction;
                            command.CommandText = "ALTER TABLE LocationMapping ADD COLUMN FilterCondition TEXT;";
                            await command.ExecuteNonQueryAsync();
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Error adding column FilterCondition to LocationMapping (may already exist)");
                    }

                    // Update version
                    using var versionCommand = connection.CreateCommand();
                    versionCommand.Transaction = transaction;
                    versionCommand.CommandText = "PRAGMA user_version = 3;";
                    await versionCommand.ExecuteNonQueryAsync();
                }

                transaction.Commit();
                _logger.LogInformation("Migrations completed successfully");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error running migrations");
                transaction.Rollback();
                throw;
            }
        }

        private async Task<List<string>> GetTableInfo(SqliteConnection connection, string tableName)
        {
            var columns = new List<string>();

            using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA table_info({tableName});";

            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                columns.Add(reader.GetString(1)); // Column name is at index 1
            }

            return columns;
        }

        private async Task<List<string>> GetTables(SqliteConnection connection)
        {
            var tables = new List<string>();

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT name FROM sqlite_master WHERE type='table';";

            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }

            return tables;
        }

        private string ComputePasswordHash(string password, string salt)
        {
            using var sha256 = System.Security.Cryptography.SHA256.Create();

            // Combine password and salt
            var saltedPassword = password + salt;
            var passwordBytes = System.Text.Encoding.UTF8.GetBytes(saltedPassword);

            // Compute hash
            var hashBytes = sha256.ComputeHash(passwordBytes);

            // Convert to string
            return Convert.ToBase64String(hashBytes);
        }
    }
}