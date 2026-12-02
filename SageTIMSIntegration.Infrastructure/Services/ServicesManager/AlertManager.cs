using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Data.Sqlite;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Alerts;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SageTIMSIntegration.Infrastructure.Services.ServicesManager
{
    public class AlertManager : IAlertManager
    {
        private readonly ISignalRHub _hub;
        private readonly ILogger<AlertManager> _logger;
        private readonly SqliteConnection _configDb;

        public AlertManager(
            ISignalRHub hub,
            ILogger<AlertManager> logger,
            SqliteConnection configDb)
        {
            _hub = hub;
            _logger = logger;
            _configDb = configDb;
        }

        public async Task RaiseAlert(AlertDefinition alert, object context)
        {
            try
            {
                // 1. Log alert
                _logger.LogWarning($"Alert raised: {alert.AlertId}");

                // 2. Store in database
                await StoreAlert(alert, context);

                // 3. Notify web interface
                var notification = new AlertNotification
                {
                    AlertId = alert.AlertId,
                    Title = alert.Title,
                    Severity = alert.Severity,
                    Description = alert.Description,
                    Timestamp = DateTime.UtcNow,
                    Context = context
                };

                await _hub.NotifyAlert(notification);

                // 4. Handle critical alerts
                if (alert.Severity == AlertSeverity.Critical)
                {
                    await HandleCriticalAlert(alert, context);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error raising alert {AlertId}", alert.AlertId);
                throw;
            }
        }

        private async Task StoreAlert(AlertDefinition alert, object context)
        {
            try
            {
                // Open connection before use
                await _configDb.OpenAsync();

                const string sql = @"
                    INSERT INTO Alerts (
                        AlertId, Title, Description, Severity,
                        Context, CreatedAt, Acknowledged
                    ) VALUES (
                        @AlertId, @Title, @Description, @Severity,
                        @Context, @CreatedAt, @Acknowledged
                    )";

                using (var cmd = new SqliteCommand(sql, _configDb))
                {
                    cmd.Parameters.AddWithValue("@AlertId", alert.AlertId);
                    cmd.Parameters.AddWithValue("@Title", alert.Title);
                    cmd.Parameters.AddWithValue("@Description", alert.Description);
                    cmd.Parameters.AddWithValue("@Severity", (int)alert.Severity);

                    // Handle exception serialization
                    var safeContext = context is Exception ex
                        ? new
                        {
                            Message = ex.Message,
                            StackTrace = ex.StackTrace,
                            Source = ex.Source
                        }
                        : context;

                    cmd.Parameters.AddWithValue("@Context", System.Text.Json.JsonSerializer.Serialize(safeContext));
                    cmd.Parameters.AddWithValue("@CreatedAt", DateTime.UtcNow.ToString("O"));
                    cmd.Parameters.AddWithValue("@Acknowledged", false);

                    await cmd.ExecuteNonQueryAsync();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error storing alert {AlertId} in database", alert.AlertId);
                throw;
            }
            finally
            {
                // Ensure connection is closed
                if (_configDb.State == System.Data.ConnectionState.Open)
                    await _configDb.CloseAsync();
            }
        }

        private async Task HandleCriticalAlert(AlertDefinition alert, object context)
        {
            // Implement escalation logic for critical alerts
            // As specified in the technical document
            _logger.LogCritical($"Critical alert: {alert.AlertId}");

            // Additional handling based on alert type
            switch (alert.AlertId)
            {
                case "DEVICE_OFFLINE":
                    await HandleDeviceOffline(context);
                    break;
                case "QUEUE_OVERFLOW":
                    await HandleQueueOverflow(context);
                    break;
                case "DATABASE_ERROR":
                    await HandleDatabaseError(context);
                    break;
            }
        }

        public async Task<List<AlertDefinition>> GetAlerts(
            AlertSeverity? severity,
            DateTime? startDate,
            DateTime? endDate,
            bool includeAcknowledged
        )
        {
            _logger.LogInformation(
                "Retrieving alerts with filters: Severity={Severity}, StartDate={StartDate}, EndDate={EndDate}, IncludeAcknowledged={IncludeAcknowledged}",
                severity, startDate, endDate, includeAcknowledged);

            var alerts = new List<AlertDefinition>();
            int acknowledgedCount = 0;
            int unacknowledgedCount = 0;

            try
            {
                _logger.LogDebug("Opening database connection");
                await _configDb.OpenAsync();

                var sql = @"
    SELECT Id, AlertId, Title, Severity, Description, CreatedAt, Context, Acknowledged
    FROM Alerts
    WHERE (@Severity IS NULL OR Severity = @Severity)
    AND (@StartDate IS NULL OR CreatedAt >= @StartDate)
    AND (@EndDate IS NULL OR CreatedAt <= @EndDate)
    AND (@IncludeAcknowledged = Acknowledged)
    ORDER BY CreatedAt DESC";

                using var cmd = new SqliteCommand(sql, _configDb);
                cmd.Parameters.AddWithValue("@Severity",
                    severity.HasValue ? (int)severity.Value : (object)DBNull.Value);
                cmd.Parameters.AddWithValue("@StartDate", startDate?.ToString("O") ?? (object)DBNull.Value);
                cmd.Parameters.AddWithValue("@EndDate", endDate?.ToString("O") ?? (object)DBNull.Value);
                cmd.Parameters.AddWithValue("@IncludeAcknowledged", includeAcknowledged ? 1 : 0);

                _logger.LogDebug("Executing SQL query with parameters: {@Parameters}", new
                {
                    Severity = severity,
                    StartDate = startDate,
                    EndDate = endDate,
                    IncludeAcknowledged = includeAcknowledged
                });

                using var reader = await cmd.ExecuteReaderAsync();
                _logger.LogDebug("Query executed, processing results");

                while (await reader.ReadAsync())
                {
                    var id = reader.GetString(0);
                    var isAcknowledged = reader.GetBoolean(7);

                    // Track acknowledgment counts
                    if (isAcknowledged)
                        acknowledgedCount++;
                    else
                        unacknowledgedCount++;

                    _logger.LogTrace("Processing alert {AlertId}, Acknowledged={IsAcknowledged}", id, isAcknowledged);

                    var contextString = reader.GetString(6);

                    // Extract invoice data from Context
                    var extractedData = new Dictionary<string, object>();
                    try
                    {
                        // Find JSON part within the context string
                        int startIndex = contextString.IndexOf('{');
                        int endIndex = contextString.LastIndexOf('}');

                        if (startIndex >= 0 && endIndex > startIndex)
                        {
                            string jsonPart = contextString.Substring(startIndex, endIndex - startIndex + 1);

                            // Parse the JSON
                            using (JsonDocument doc = JsonDocument.Parse(jsonPart))
                            {
                                JsonElement root = doc.RootElement;

                                // Extract the required fields
                                if (root.TryGetProperty("DocumentId", out JsonElement docIdElement))
                                    extractedData["DocumentId"] = docIdElement.GetInt32();

                                if (root.TryGetProperty("Status", out JsonElement statusElement))
                                    extractedData["Status"] = statusElement.GetInt32();

                                if (root.TryGetProperty("ProcessingAttempt", out JsonElement attemptElement))
                                    extractedData["ProcessingAttempt"] = attemptElement.GetInt32();

                                if (root.TryGetProperty("ErrorMessage", out JsonElement errorElement))
                                    extractedData["ErrorMessage"] = errorElement.GetString();

                                if (root.TryGetProperty("DocumentNumber", out JsonElement docNumElement))
                                    extractedData["DocumentNumber"] = docNumElement.GetString();

                                // Extract InvoiceNumber from nested Data object
                                if (root.TryGetProperty("Data", out JsonElement dataElement) &&
                                    dataElement.TryGetProperty("InvoiceNumber", out JsonElement invoiceElement))
                                    extractedData["InvoiceNumber"] = invoiceElement.GetString();
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to parse Context JSON for alert {AlertId}", id);
                        // Continue processing even if JSON parsing fails
                    }

                    alerts.Add(new AlertDefinition
                    {
                        AlertId = id,
                        Title = reader.GetString(1),
                        Severity = (AlertSeverity)reader.GetInt32(3),
                        Description = reader.GetString(4),
                        RequiresAcknowledgment = true, // Set this based on your business logic
                        Acknowledged = isAcknowledged, // Uncommented and using the stored value
                        CreatedAt = reader.GetString(5),
                        Context = extractedData
                    });
                }

                _logger.LogInformation(
                    "Retrieved {TotalCount} alerts: {AcknowledgedCount} acknowledged, {UnacknowledgedCount} unacknowledged",
                    alerts.Count, acknowledgedCount, unacknowledgedCount);

                return alerts;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving alerts with filters: {@Filters}", new
                {
                    Severity = severity,
                    StartDate = startDate,
                    EndDate = endDate,
                    IncludeAcknowledged = includeAcknowledged
                });
                throw;
            }
            finally
            {
                if (_configDb.State == System.Data.ConnectionState.Open)
                {
                    _logger.LogDebug("Closing database connection");
                    await _configDb.CloseAsync();
                }
            }
        }

        public async Task AcknowledgeAlert(int alertId, string acknowledgedBy)
        {
            _logger.LogDebug("Starting AcknowledgeAlert for alertId: {AlertId} by user: {User}", alertId,
                acknowledgedBy);

            try
            {
                _logger.LogDebug("Opening database connection");
                await _configDb.OpenAsync();

                const string sql = @"
            UPDATE Alerts
            SET Acknowledged = 1,
                AcknowledgedAt = @AcknowledgedAt,
                AcknowledgedBy = @AcknowledgedBy
            WHERE Id = @AlertId";

                using var cmd = new SqliteCommand(sql, _configDb);
                cmd.Parameters.AddWithValue("@AlertId", alertId);
                var acknowledgedAt = DateTime.UtcNow.ToString("O");
                cmd.Parameters.AddWithValue("@AcknowledgedAt", acknowledgedAt);
                cmd.Parameters.AddWithValue("@AcknowledgedBy", acknowledgedBy);

                _logger.LogDebug("Executing SQL command to acknowledge alert {AlertId} with timestamp {Timestamp}",
                    alertId, acknowledgedAt);

                int rowsAffected = await cmd.ExecuteNonQueryAsync();

                _logger.LogInformation(
                    "Alert {AlertId} acknowledged by {User} at {Timestamp}. Rows affected: {RowsAffected}",
                    alertId, acknowledgedBy, acknowledgedAt, rowsAffected);

                // Check if the alert was actually updated
                if (rowsAffected == 0)
                {
                    _logger.LogWarning("No alert found with ID {AlertId} to acknowledge", alertId);
                }
            }
            catch (SqliteException sqlEx)
            {
                _logger.LogError(sqlEx,
                    "Database error acknowledging alert {AlertId}. Error code: {ErrorCode}, Message: {ErrorMessage}",
                    alertId, sqlEx.ErrorCode, sqlEx.Message);
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Unexpected error acknowledging alert {AlertId}. Error type: {ErrorType}",
                    alertId, ex.GetType().Name);
                throw;
            }
            finally
            {
                if (_configDb.State == System.Data.ConnectionState.Open)
                {
                    _logger.LogDebug("Closing database connection");
                    await _configDb.CloseAsync();
                }
            }
        }

        private async Task HandleDeviceOffline(object context)
        {
            // Implement device offline handling
            _logger.LogWarning("Handling device offline alert");
        }

        private async Task HandleQueueOverflow(object context)
        {
            // Implement queue overflow handling
            _logger.LogWarning("Handling queue overflow alert");
        }

        private async Task HandleDatabaseError(object context)
        {
            // Implement database error handling
            _logger.LogWarning("Handling database error alert");
        }
    }
}