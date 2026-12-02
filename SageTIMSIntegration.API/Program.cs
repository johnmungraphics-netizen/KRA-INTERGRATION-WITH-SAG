using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.OpenApi.Models;
using Serilog;
using Serilog.Events;
using SageTIMSIntegration.API.Middleware;
using System.Text.Json.Serialization;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Infrastructure.Services.ServicesManager;
using SageTIMSIntegration.Infrastructure.Data.SQLite;
using SageTIMSIntegration.Infrastructure.Data.SQLServer;
using SageTIMSIntegration.Infrastructure.Services.SignalR;
using SageTIMSIntegration.Infrastructure.Services.DeviceCommunication;
using SageTIMSIntegration.Infrastructure.Services.QRCode;
using Microsoft.Data.Sqlite;
using System.Data.SqlClient;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    ContentRootPath = AppDomain.CurrentDomain.BaseDirectory,
    Args = args
});

// Explicitly add configuration files - make sure to load appsettings.API.json
builder.Configuration.AddJsonFile(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "appsettings.API.json"), optional: false);
builder.WebHost.UseUrls("http://localhost:5000");

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "api-log-.txt"),
        rollingInterval: RollingInterval.Day,
        outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

try
{
    Log.Information("Starting SAGE TIMS Integration API");

    // Get SQLite connection string (only required configuration from settings)
    var sqliteConnectionString = builder.Configuration.GetConnectionString("SQLite");
    if (string.IsNullOrEmpty(sqliteConnectionString))
    {
        // Use default if not specified
        sqliteConnectionString = "Data Source=C:\\FBtemp\\Data\\fiscal.db";
        Log.Warning("SQLite connection string not found in configuration. Using default: {ConnectionString}", sqliteConnectionString);
    }

    // Validate SignalR configuration
    var hubEndpoint = builder.Configuration.GetValue<string>("SignalR:Endpoints:FiscalHub");
    if (string.IsNullOrEmpty(hubEndpoint))
        throw new InvalidOperationException("SignalR hub endpoint configuration is missing");

    var hubUrl = builder.Configuration.GetValue<string>("SignalR:HubUrl");
    var isSignalREnabled = builder.Configuration.GetValue<bool>("SignalR:Enabled");

    // Create a SQLiteInitializer to ensure the database is properly initialized
    var loggerFactory = new Serilog.Extensions.Logging.SerilogLoggerFactory(Log.Logger);
    var sqliteInitializer = new SqliteInitializer(
        sqliteConnectionString,
        loggerFactory.CreateLogger<SqliteInitializer>());

    // Initialize the database schema if needed
    Log.Information("Initializing SQLite database...");
    await sqliteInitializer.InitializeDatabase();
    Log.Information("SQLite database initialization completed");

    // Now create the configuration repository to load settings from SQLite
    var configRepo = new ConfigurationRepository(
        sqliteConnectionString,
        loggerFactory.CreateLogger<ConfigurationRepository>());

    // Verify the database structure
    await configRepo.EnsureDatabaseCreated();

    // Load settings from database
    Log.Information("Loading system settings from database...");
    var systemSettings = await configRepo.GetSystemSettings();
    if (systemSettings == null)
        throw new InvalidOperationException("Failed to load system settings from database");

    Log.Information("Successfully loaded system settings from database");

    builder.Host.UseSerilog();

    // API Services
    builder.Services.AddControllers()
        .AddJsonOptions(options =>
        {
            options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        });

    builder.Services.AddHealthChecks();

    builder.Services.AddCors(options =>
    {
        options.AddPolicy("AllowedOrigins", policy =>
        {
            // During development, allow both the Vue dev server and the production origins
            var configuredOrigins = builder.Configuration.GetSection("AllowedOrigins").Get<string[]>();

            if (configuredOrigins != null && configuredOrigins.Length > 0)
            {
                // Make sure development URLs are included
                var allOrigins = new List<string>(configuredOrigins);
                if (!allOrigins.Contains("http://localhost:5001"))
                    allOrigins.Add("http://localhost:5001");
                if (!allOrigins.Contains("http://localhost:5173"))
                    allOrigins.Add("http://localhost:5173");

                policy.WithOrigins(allOrigins.ToArray())
                    .AllowAnyMethod()
                    .AllowAnyHeader()
                    .AllowCredentials();
            }
            else
            {
                // If no origins configured, allow any origin (for development)
                policy.SetIsOriginAllowed(_ => true)
                    .AllowAnyMethod()
                    .AllowAnyHeader()
                    .AllowCredentials();
            }
        });
    });

    builder.Services.AddSignalR(options =>
    {
        options.EnableDetailedErrors = true;
        options.MaximumReceiveMessageSize = 1024 * 1024;
    });

    // Core Services Configuration  
    builder.Services.AddSingleton(systemSettings);
    builder.Services.AddSingleton(_ => new SqliteConnection(sqliteConnectionString));

    Log.Information("Configuring core services...");

    builder.Services.AddSingleton<ConfigurationRepository>(provider =>
        new ConfigurationRepository(
            sqliteConnectionString,
            provider.GetRequiredService<ILogger<ConfigurationRepository>>()));

    builder.Services.AddSingleton<QueueRepository>(provider =>
        new QueueRepository(
            sqliteConnectionString,
            provider.GetRequiredService<ILogger<QueueRepository>>()));

    builder.Services.AddSingleton<IConfigurationRepository>(provider =>
        provider.GetRequiredService<ConfigurationRepository>());

    // Build SAGE connection string from individual components
    string sageConnectionString;

    // Check if we have the individual components
    if (systemSettings.DeviceDefaults.TryGetValue("SageServer", out var server) &&
        systemSettings.DeviceDefaults.TryGetValue("SageDatabase", out var database))
    {
        // Build connection string from components
        var connBuilder = new SqlConnectionStringBuilder();
        connBuilder.DataSource = server;
        connBuilder.InitialCatalog = database;

        // Check authentication method
        bool useIntegratedSecurity = true; // Default to Windows Auth
        if (systemSettings.DeviceDefaults.TryGetValue("SageUseIntegratedSecurity", out var integratedSecurityStr))
        {
            if (bool.TryParse(integratedSecurityStr, out var parsed))
                useIntegratedSecurity = parsed;
        }

        if (useIntegratedSecurity)
        {
            connBuilder.IntegratedSecurity = true;
        }
        else if (systemSettings.DeviceDefaults.TryGetValue("SageUsername", out var username) &&
                 systemSettings.DeviceDefaults.TryGetValue("SagePassword", out var password))
        {
            connBuilder.IntegratedSecurity = false;
            connBuilder.UserID = username;
            connBuilder.Password = password;
        }
        else
        {
            // Missing SQL auth credentials, fall back to Windows auth
            connBuilder.IntegratedSecurity = true;
            Log.Warning("SQL Authentication selected but credentials missing. Falling back to Windows Authentication.");
        }

        // Add timeout if specified
        if (systemSettings.DeviceDefaults.TryGetValue("SageConnectionTimeout", out var timeoutStr) &&
            int.TryParse(timeoutStr, out var timeout))
        {
            connBuilder.ConnectTimeout = timeout;
        }

        // Add MultipleActiveResultSets=true for better performance
        connBuilder.MultipleActiveResultSets = true;

        sageConnectionString = connBuilder.ConnectionString;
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
        sageConnectionString = builder.Configuration.GetConnectionString("SageDatabase");
        if (string.IsNullOrEmpty(sageConnectionString))
        {
            // Use default if not specified
            sageConnectionString = "Server=localhost;Database=cil_18_02;User Id=sa;Password=Kel@dead-1ub;MultipleActiveResultSets=true";
            Log.Warning("SAGE database connection string not found in settings or configuration. Using default connection string.");
        }
        else
        {
            Log.Warning("Using SAGE connection string from appsettings.json. Consider moving connection settings to the database.");
        }
    }

    Log.Information("SAGE Database connection configured successfully");

    // Add database context with the built connection string
    builder.Services.AddSingleton<DatabaseContext>(provider =>
        new DatabaseContext(
            sageConnectionString,
            provider.GetRequiredService<ILogger<DatabaseContext>>(),
            provider.GetRequiredService<SystemSettings>()));

    // SignalR Services
    Log.Information("Configuring SignalR services...");

    // Register the string values needed by SignalR services
    // NOTE: This is the critical change - registering the strings for dependency injection
    builder.Services.AddSingleton<string>(hubEndpoint);
    if (!string.IsNullOrEmpty(hubUrl))
    {
        builder.Services.AddSingleton<string>(hubUrl);
    }

    // Now register the SignalR services
    builder.Services.AddSingleton<ISignalRConnectionManager, SignalRConnectionManager>();
    builder.Services.AddSingleton<IDeviceBroadcastService, DeviceBroadcastService>();
    builder.Services.AddSingleton<IAlertBroadcastService, AlertBroadcastService>();
    builder.Services.AddSingleton<FiscalHubBase, FiscalHubSignalR>();
    builder.Services.AddSingleton<IHubService>(sp => sp.GetRequiredService<FiscalHubBase>());
    builder.Services.AddSingleton<ISignalRHub>(sp => sp.GetRequiredService<FiscalHubBase>());
    builder.Services.AddSingleton<IFiscalHub>(sp => sp.GetRequiredService<FiscalHubBase>());

    // Business Services
    Log.Information("Configuring business services...");
    builder.Services.AddSingleton<RetryManager>(provider =>
        new RetryManager(
            provider.GetRequiredService<ILogger<RetryManager>>(),
            new RetryManager.RetryPolicy
            {
                MaxAttempts = systemSettings.MaxRetries,
                InitialDelay = TimeSpan.FromSeconds(1),
                BackoffMultiplier = 2.0,
                MaxDelay = TimeSpan.FromSeconds(30)
            }));

    builder.Services.AddSingleton<IAlertManager, AlertManager>();

    builder.Services.AddSingleton<IQueueManager, QueueManager>();
    builder.Services.AddSingleton<IDeviceManager, DeviceService>();
    builder.Services.AddSingleton<ValidationService>();

    // Get QR code path from settings
    var qrCodeBasePath = systemSettings.QRCodeBasePath;
    if (string.IsNullOrEmpty(qrCodeBasePath))
    {
        qrCodeBasePath = builder.Configuration.GetValue<string>("SystemSettings:QRCodeBasePath");
        if (string.IsNullOrEmpty(qrCodeBasePath))
        {
            qrCodeBasePath = "C:\\FBtemp\\QRCodes";
            Log.Warning("QR code base path is missing from both settings and configuration. Using default path: {Path}", qrCodeBasePath);
        }
    }

    builder.Services.AddSingleton<QRCodeGenerator>(provider =>
        new QRCodeGenerator(
            provider.GetRequiredService<ILogger<QRCodeGenerator>>(),
            qrCodeBasePath));

    builder.Services.AddSingleton<ConnectionPool>();
    builder.Services.AddSingleton<IDeviceMonitor, DeviceMonitor>();

    // Add authentication service
    builder.Services.AddSingleton<SageTIMSIntegration.Infrastructure.Security.AuthenticationService>(provider =>
        new SageTIMSIntegration.Infrastructure.Security.AuthenticationService(
            sqliteConnectionString,
            provider.GetRequiredService<ILogger<SageTIMSIntegration.Infrastructure.Security.AuthenticationService>>(),
            builder.Configuration
        )
    );

    // Configure JWT authentication
    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = builder.Configuration["JWT:Issuer"] ?? "SageTIMSIntegration",
                ValidAudience = builder.Configuration["JWT:Audience"] ?? "SageTIMSIntegrationAPI",
                IssuerSigningKey = new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes(builder.Configuration["JWT:Secret"] ??
                                           "ThisIsADefaultSecretKeyThatShouldBeChangedInProduction"))
            };
        });

    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(c =>
    {
        c.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "SAGE TIMS Integration API",
            Version = "v1",
            Description = "API for SAGE TIMS Integration Service"
        });
    });

    // Update DatabaseHealthCheck to use the built connection string
    builder.Services.AddHealthChecks()
        .AddCheck<HealthChecks.DatabaseHealthCheck>(
            "Database",
            failureStatus: Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Degraded,
            tags: new[] { "db" });

    // Configure DatabaseHealthCheck with the built connection string
    builder.Services.AddSingleton(new HealthChecks.DatabaseHealthCheckOptions { ConnectionString = sageConnectionString });

    Log.Information("Building application...");
    var app = builder.Build();

    if (app.Environment.IsDevelopment())
    {
        app.UseSwagger();
        app.UseSwaggerUI(c =>
        {
            c.SwaggerEndpoint("/swagger/v1/swagger.json", "SAGE TIMS Integration API v1");
            c.RoutePrefix = string.Empty;
        });
    }
    else
    {
        app.UseHsts();
        app.UseHttpsRedirection();
    }

    // Define Vue dist directory in wwwroot folder
    var vueDist = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wwwroot");
    Log.Information("Serving Vue.js static files from: {Path}", vueDist);

    // Ensure the directory exists
    if (!Directory.Exists(vueDist))
    {
        Directory.CreateDirectory(vueDist);
        Log.Information("Created wwwroot directory for Vue.js static files");
    }

    // Configure default files (important for SPA)
    app.UseDefaultFiles(new DefaultFilesOptions
    {
        DefaultFileNames = new List<string> { "index.html" }
    });

    // Configure static files with specific provider to serve Vue dist
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(vueDist),
        RequestPath = ""
    });

    // Apply CORS before any other middleware that might handle requests
    app.UseCors("AllowedOrigins");
    app.UseErrorHandler();
    app.UseRouting();
    app.UseAuthentication();
    app.UseAuthorization();

    app.MapControllers();

    // Add SPA fallback to route non-API requests to index.html
    app.MapFallbackToFile("index.html");

    app.MapHub<FiscalHub>(hubEndpoint);
    app.MapHealthChecks("/health");

    Log.Information("API ready to handle requests at http://localhost:5000");
    await app.RunAsync();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
    throw;
}
finally
{
    Log.CloseAndFlush();
}

// Add DatabaseHealthCheck supporting class
namespace HealthChecks
{
    public class DatabaseHealthCheckOptions
    {
        public string ConnectionString { get; set; }
    }

    public class DatabaseHealthCheck : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
    {
        private readonly string _connectionString;
        private readonly ILogger<DatabaseHealthCheck> _logger;

        public DatabaseHealthCheck(
            DatabaseHealthCheckOptions options,
            ILogger<DatabaseHealthCheck> logger)
        {
            _connectionString = options.ConnectionString ??
                throw new ArgumentNullException(nameof(options.ConnectionString), "Connection string is required");
            _logger = logger;
        }

        public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
            Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            try
            {
                using var connection = new SqlConnection(_connectionString);
                await connection.OpenAsync(cancellationToken);

                using var command = connection.CreateCommand();
                command.CommandText = "SELECT 1";
                await command.ExecuteScalarAsync(cancellationToken);

                return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy("Database connection is healthy");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Database health check failed");
                return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy("Database connection failed", ex);
            }
        }
    }
}