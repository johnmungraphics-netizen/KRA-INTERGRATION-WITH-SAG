using SageTIMSIntegration.Service.BackgroundServices;
using SageTIMSIntegration.Infrastructure.Data.SQLite;
using SageTIMSIntegration.Infrastructure.Data.SQLServer;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Infrastructure.Services.ServicesManager;
using Serilog;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Service.Monitoring;
using SageTIMSIntegration.Infrastructure.Services.DeviceCommunication;
using SageTIMSIntegration.Infrastructure.Services.SignalR;
using Microsoft.Data.Sqlite;
using SageTIMSIntegration.Infrastructure.Services.QRCode;
using SageTIMSIntegration.Infrastructure.Services.TremolDevice;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Data.SqlClient;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Models.Transaction;
using QueueStatistics = SageTIMSIntegration.Core.Interfaces.QueueStatistics;
using SageTIMSIntegration.Core.Models.Alerts;

namespace SageTIMSIntegration.Service
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            // Check command line arguments for reinitialize flag
            bool reinitializeDatabase = args.Contains("--reinitialize-database");

            var configuration = new ConfigurationBuilder()
                .SetBasePath(AppDomain.CurrentDomain.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
                .AddJsonFile($"appsettings.{Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production"}.json", optional: true, reloadOnChange: true)
                .AddEnvironmentVariables()
                .Build();

            // Create the log directory first
            var logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
            try
            {
                Directory.CreateDirectory(logDir);
                Console.WriteLine($"Log directory created or verified: {logDir}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error creating log directory: {ex.Message}");
            }

            // Then configure the logger with separate configuration for each sink
            var logConfig = new LoggerConfiguration()
                .ReadFrom.Configuration(configuration)
                .WriteTo.Console();

            // Add text file sink
            logConfig.WriteTo.File(
                path: Path.Combine(logDir, "log_.txt"),
                rollingInterval: RollingInterval.Day,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}");

            // Add JSON file sink separately using a different method
            logConfig.WriteTo.File(
                new Serilog.Formatting.Compact.CompactJsonFormatter(),
                path: Path.Combine(logDir, "log_.json"),
                rollingInterval: RollingInterval.Day);

            // Create the logger
            Log.Logger = logConfig.CreateLogger();

            Log.Information("Logging initialized with file output to: {LogDirectory}", logDir);

            try
            {
                Log.Information("Starting SAGE TIMS Integration Service");

                // Get SQLite connection string - this is the only connection we need from configuration
                var sqliteConnectionString = configuration.GetConnectionString("SQLite");
                if (string.IsNullOrEmpty(sqliteConnectionString))
                {
                    sqliteConnectionString = "Data Source=C:\\FBtemp\\Data\\fiscal.db";
                    Log.Warning("SQLite connection string not found in configuration. Using default: {ConnectionString}", sqliteConnectionString);
                }

                // Create SQLite initializer and run it
                var sqliteInitializer = new SqliteInitializer(
                    sqliteConnectionString,
                    new Serilog.Extensions.Logging.SerilogLoggerFactory(Log.Logger).CreateLogger<SqliteInitializer>());

                Log.Information("Initializing SQLite database...");
                await sqliteInitializer.InitializeDatabase();
                Log.Information("SQLite database initialization completed");

                // Load settings from SQLite to use for host configuration
                var configRepo = new ConfigurationRepository(
                    sqliteConnectionString,
                    new Serilog.Extensions.Logging.SerilogLoggerFactory(Log.Logger).CreateLogger<ConfigurationRepository>());

                // Verify database structure without trying to recreate tables
                await configRepo.EnsureDatabaseCreated();

                var settings = await configRepo.GetSystemSettings();

                // Validate settings before continuing
                ValidateConfiguration(settings);
                Log.Information("Service configuration loaded successfully from database");

                var host = CreateHostBuilder(args, configuration, settings, sqliteConnectionString).Build();

                // Initialize database and triggers
                using (var scope = host.Services.CreateScope())
                {
                    var services = scope.ServiceProvider;
                    try
                    {
                        // Initialize SQL Server objects
                        Log.Information("Initializing SQL Server database objects...");
                        var sqlServerInitializer = services.GetRequiredService<SqlServerInitializer>();
                        await sqlServerInitializer.InitializeDatabase(reinitializeDatabase);
                        Log.Information("SQL Server database initialization completed");

                        // Test SAGE database connection
                        var dbContext = services.GetRequiredService<DatabaseContext>();
                        var connected = await dbContext.TestConnection();
                        if (!connected)
                        {
                            throw new Exception("Could not connect to SAGE database. Please check connection settings in the SystemSettings table.");
                        }

                        Log.Information("Successfully connected to SAGE database");
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "An error occurred while initializing the service");
                        throw;
                    }
                }

                await host.RunAsync();
            }
            catch (Exception ex)
            {
                Log.Fatal(ex, "Service terminated unexpectedly");
                throw;
            }
            finally
            {
                Log.CloseAndFlush();
            }
        }

        public static IHostBuilder CreateHostBuilder(string[] args, IConfiguration configuration, SystemSettings systemSettings, string sqliteConnectionString)
        {
            // Get SignalR settings from configuration for now
            var signalRHubUrl = configuration.GetValue<string>("SignalR:HubUrl");
            if (string.IsNullOrEmpty(signalRHubUrl))
                throw new InvalidOperationException("SignalR hub URL is missing from configuration");

            var retryIntervalSeconds = configuration.GetValue<int>("SignalR:RetryIntervalSeconds", 5);
            var maxRetryAttempts = configuration.GetValue<int>("SignalR:MaxRetryAttempts", 10);

            // Get SignalR enablement flag - allows disabling during development if needed
            var useSignalR = configuration.GetValue<bool>("SignalR:Enabled", true);

            return Host.CreateDefaultBuilder(args)
                .UseWindowsService(options =>
                {
                    options.ServiceName = "SAGE TIMS Integration Service";
                })
                .ConfigureServices((hostContext, services) =>
                {
                // Configure logging
                services.AddLogging(builder =>
                {
                    builder.ClearProviders();
                    builder.AddSerilog(dispose: true);
                });

                // Add validation service
                services.AddSingleton<ValidationService>();

                // Add validated configuration from database
                services.AddSingleton(systemSettings);

                // Add database connections with explicit configuration
                services.AddSingleton(_ => new SqliteConnection(sqliteConnectionString));

                // Add repositories with explicit configurations
                services.AddSingleton<ConfigurationRepository>(provider =>
                    new ConfigurationRepository(
                        sqliteConnectionString,
                        provider.GetRequiredService<ILogger<ConfigurationRepository>>()));

                services.AddSingleton<QueueRepository>(provider =>
                    new QueueRepository(
                        sqliteConnectionString,
                        provider.GetRequiredService<ILogger<QueueRepository>>()));
                    // Build SAGE connection string from individual components
                    string sageConnectionString;
                   

                    
                    // Check if we have the individual components
                    if (systemSettings.DeviceDefaults.TryGetValue("SageServer", out var server) &&
                        systemSettings.DeviceDefaults.TryGetValue("SageDatabase", out var database))
                    {
                        // Build connection string from components
                        var builder = new SqlConnectionStringBuilder();
                        builder.DataSource = server;
                        builder.InitialCatalog = database;

                        bool trustServerCertificate = true; // Default to Windows Auth
                        if (systemSettings.DeviceDefaults.TryGetValue("SageTrustServerCertificate", out var trustServerCertificateStr))
                        {
                            if (bool.TryParse(trustServerCertificateStr, out var parsed))
                                trustServerCertificate = parsed;
                        }
                        if (trustServerCertificate)
                        {
                            builder.TrustServerCertificate = true;
                        }




                        // Check authentication method
                        bool useIntegratedSecurity = true; // Default to Windows Auth
                        if (systemSettings.DeviceDefaults.TryGetValue("SageUseIntegratedSecurity", out var integratedSecurityStr))
                        {
                            if (bool.TryParse(integratedSecurityStr, out var parsed))
                                useIntegratedSecurity = parsed;
                        }

                        if (useIntegratedSecurity)
                        {
                            builder.IntegratedSecurity = true;
                        }
                        else
                        if (systemSettings.DeviceDefaults.TryGetValue("SageUsername", out var username) &&
                                 systemSettings.DeviceDefaults.TryGetValue("SagePassword", out var password))
                        {
                            //builder.TrustServerCertificate = true;
                            builder.IntegratedSecurity = false;
                            builder.UserID = username;
                            builder.Password = password;
                        }
                        else
                        {
                            // Missing SQL auth credentials, fall back to Windows auth
                            builder.IntegratedSecurity = true;
                            Log.Warning("SQL Authentication selected but credentials missing. Falling back to Windows Authentication.");
                        }

                        // Add timeout if specified
                        if (systemSettings.DeviceDefaults.TryGetValue("SageConnectionTimeout", out var timeoutStr) &&
                            int.TryParse(timeoutStr, out var timeout))
                        {
                            builder.ConnectTimeout = timeout;
                        }

                        // Add MultipleActiveResultSets=true for better performance
                        builder.MultipleActiveResultSets = true;

                        sageConnectionString = builder.ConnectionString;
                        Log.Information("Using connection string built from individual components for SAGE database");
                    }
                    // Fall back to direct connection string if available
                    else if (systemSettings.DeviceDefaults.TryGetValue("SageConnectionString", out var connStr))
                    {
                        sageConnectionString = connStr;
                        Log.Information("Using stored full connection string for SAGE database");
                    }
                    else
                    {
                        // Fallback to appsettings.json if missing from database
                        sageConnectionString = configuration.GetConnectionString("SageDatabase");
                        if (string.IsNullOrEmpty(sageConnectionString))
                        {
                            // Use default connection string if none found
                            sageConnectionString = "Server=localhost;Database=cil_18_02;User Id=sa;Password=Kel@dead-1ub;MultipleActiveResultSets=true";
                            Log.Warning("SAGE database connection settings not found in database or configuration. Using default connection string.");
                        }
                        else
                        {
                            Log.Warning("Using SAGE connection string from appsettings.json. Consider moving connection settings to the database.");
                        }
                    }

                    // Register SQL Server Initializer
                    services.AddSingleton<SqlServerInitializer>(provider =>
                        new SqlServerInitializer(
                            sageConnectionString,
                            provider.GetRequiredService<ILogger<SqlServerInitializer>>()));

                    services.AddSingleton<DatabaseContext>(provider =>
                        new DatabaseContext(
                            sageConnectionString,
                            provider.GetRequiredService<ILogger<DatabaseContext>>(),
                            systemSettings));

                    services.AddSingleton<IConfigurationRepository>(provider =>
                        provider.GetRequiredService<ConfigurationRepository>());

                    // Add RetryManager with explicit configuration
                    services.AddSingleton<RetryManager>(provider =>
                        new RetryManager(
                            provider.GetRequiredService<ILogger<RetryManager>>(),
                            new RetryManager.RetryPolicy
                            {
                                MaxAttempts = systemSettings.MaxRetries,
                                InitialDelay = TimeSpan.FromSeconds(1),
                                BackoffMultiplier = 2.0,
                                MaxDelay = TimeSpan.FromSeconds(30)
                            }));

                    // SignalR services - conditionally register based on configuration
                    if (useSignalR)
                    {
                        // Add SignalR connection manager with explicit parameters
                        services.AddSingleton<ISignalRConnectionManager>(provider =>
                            new SignalRConnectionManager(
                                provider.GetRequiredService<ILogger<SignalRConnectionManager>>(),
                                signalRHubUrl,
                                retryIntervalSeconds,
                                maxRetryAttempts
                            ));

                        // Add broadcast services
                        services.AddSingleton<IDeviceBroadcastService, DeviceBroadcastService>();
                        services.AddSingleton<IAlertBroadcastService, AlertBroadcastService>();

                        // Add hub services with fully qualified names
                        services.AddSingleton<SageTIMSIntegration.Infrastructure.Services.SignalR.FiscalHubBase,
                                            SageTIMSIntegration.Infrastructure.Services.SignalR.FiscalHubSignalR>();

                        services.AddSingleton<IHubService>(sp =>
                            sp.GetRequiredService<SageTIMSIntegration.Infrastructure.Services.SignalR.FiscalHubBase>());

                        services.AddSingleton<ISignalRHub>(sp =>
                            (ISignalRHub)sp.GetRequiredService<SageTIMSIntegration.Infrastructure.Services.SignalR.FiscalHubBase>());

                        services.AddSingleton<IFiscalHub>(sp =>
                            (IFiscalHub)sp.GetRequiredService<SageTIMSIntegration.Infrastructure.Services.SignalR.FiscalHubBase>());
                    }
                    else
                    {
                        // Add dummy implementations for development without SignalR
                        Log.Information("SignalR integration is disabled. Using dummy implementations for development.");
                        services.AddSingleton<ISignalRConnectionManager, DummySignalRConnectionManager>();
                        services.AddSingleton<IDeviceBroadcastService, DummyDeviceBroadcastService>();
                        services.AddSingleton<IAlertBroadcastService, DummyAlertBroadcastService>();
                        services.AddSingleton<IHubService, DummyHubService>();
                        services.AddSingleton<ISignalRHub, DummySignalRHub>();
                        services.AddSingleton<IFiscalHub, DummyFiscalHub>();
                    }

                    // Add managers
                    services.AddSingleton<IAlertManager, AlertManager>();
                    services.AddSingleton<IDeviceManager, DeviceService>();
                    services.AddSingleton<IQueueManager, QueueManager>();

                    // Add QRCodeGenerator with path from settings
                    services.AddSingleton<QRCodeGenerator>(provider =>
                        new QRCodeGenerator(
                            provider.GetRequiredService<ILogger<QRCodeGenerator>>(),
                            systemSettings.QRCodeBasePath));

                    // Add device services
                    services.AddSingleton<ConnectionPool>();
                    services.AddSingleton<IDeviceMonitor, DeviceMonitor>();

                    // Add background services
                    services.AddHostedService<TransactionProcessor>();
                    services.AddHostedService<MaintenanceService>();
                    services.AddHostedService<MonitoringService>();
                })
                .UseSerilog();
        }

        private static void ValidateConfiguration(SystemSettings settings)
        {
            var errors = new List<string>();

            if (settings.PollingIntervalSeconds < 1)
                errors.Add("Polling interval must be at least 1 second");

            if (settings.BatchSize < 1)
                errors.Add("Batch size must be at least 1");

            if (string.IsNullOrEmpty(settings.QRCodeBasePath))
                errors.Add("QR code base path must be specified");

            if (settings.MaxRetries < 1)
                errors.Add("Max retries must be at least 1");

            if (settings.ProcessingTimeThreshold <= 0)
                errors.Add("Processing time threshold must be greater than 0");

            if (settings.QueueWarningThreshold <= 0)
                errors.Add("Queue warning threshold must be greater than 0");

            if (settings.FailureRateThreshold <= 0 || settings.FailureRateThreshold >= 1)
                errors.Add("Failure rate threshold must be between 0 and 1");

            if (settings.TransactionRetentionDays < 1)
                errors.Add("Transaction retention days must be at least 1");

            if (errors.Any())
                throw new InvalidOperationException(
                    $"Invalid configuration: {Environment.NewLine}{string.Join(Environment.NewLine, errors)}");
        }
    }

    // Dummy implementations for development when SignalR is disabled
    public class DummySignalRConnectionManager : ISignalRConnectionManager
    {
        public bool IsConnected => true;
        public Microsoft.AspNetCore.SignalR.Client.HubConnection Connection => null;
        public Task EnsureConnected() => Task.CompletedTask;
        public Microsoft.AspNetCore.SignalR.Client.HubConnection GetConnection() => null;
        public Task StartConnection() => Task.CompletedTask;
        public Task StopConnection() => Task.CompletedTask;
        public void Dispose() { }
    }

    public class DummyDeviceBroadcastService : IDeviceBroadcastService
    {
        public Task BroadcastDeviceStatus(string deviceId, Core.Models.Device.DeviceStatus status, string[] targetGroups = null) => Task.CompletedTask;
        public Task BroadcastDeviceStatus(string deviceId, Core.Models.Device.DeviceStatus status) => Task.CompletedTask;
        public Task BroadcastTransactionStatus(TransactionStatusUpdate statusUpdate) => Task.CompletedTask;
    }

    public class DummyAlertBroadcastService : IAlertBroadcastService
    {
        public Task BroadcastAlert(Core.Models.Alerts.AlertMessage alert, string[] targetGroups = null) => Task.CompletedTask;
        public Task BroadcastNotification(Core.Models.Alerts.AlertNotification notification, string[] targetGroups = null) => Task.CompletedTask;
    }

    public class DummyHubService : IHubService
    {
        public Task UpdateDeviceStatus(string deviceId, DeviceStatus status) => Task.CompletedTask;
        public Task Start() => Task.CompletedTask;
        public Task Stop() => Task.CompletedTask;
    }

    public class DummySignalRHub : ISignalRHub
    {
        public Task UpdateDeviceStatus(string deviceId, DeviceStatus status) => Task.CompletedTask;
        public Task NotifyAlert(Core.Models.Alerts.AlertNotification alert) => Task.CompletedTask;
        public Task UpdateTransactionStatus(TransactionStatusUpdate statusUpdate) => Task.CompletedTask;
    }

    public class DummyFiscalHub : IFiscalHub
    {
        public Task UpdateTransactionStatus(TransactionStatusUpdate statusUpdate) => Task.CompletedTask;
        public Task UpdateDeviceStatus(string deviceId, DeviceStatus status) => Task.CompletedTask;
        public Task NotifyAlert(AlertNotification alert) => Task.CompletedTask;
        public Task BroadcastQueueStatistics(QueueStatistics statistics) => Task.CompletedTask;
        public Task BroadcastSystemInfo(SystemHealthInfo healthInfo) => Task.CompletedTask;
        public Task Start() => Task.CompletedTask;
        public Task Stop() => Task.CompletedTask;
    }
}