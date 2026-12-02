using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Infrastructure.Data.SQLServer;

namespace SageTIMSIntegration.Service.HealthChecks
{
    public class DatabaseHealthCheck : IHealthCheck
    {
        private readonly DatabaseContext _context;
        private readonly string _connectionString;
        private readonly ILogger<DatabaseHealthCheck> _logger;

        public DatabaseHealthCheck(
            DatabaseContext context,
            IConfiguration configuration,
            ILogger<DatabaseHealthCheck> logger)
        {
            _context = context;
            _connectionString = configuration.GetConnectionString("SageDatabase");
            _logger = logger;
        }

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            try
            {
                // Test database connection
                using var connection = new SqlConnection(_connectionString);
                await connection.OpenAsync(cancellationToken);

                // Execute simple query to verify database access
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT 1";
                await command.ExecuteScalarAsync(cancellationToken);

                return HealthCheckResult.Healthy();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Database health check failed");
                return HealthCheckResult.Unhealthy("Database connection failed", ex);
            }
        }
    }
}