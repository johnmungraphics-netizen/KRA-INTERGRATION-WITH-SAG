using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using SageTIMSIntegration.Core.Models.Transaction;
using System.Linq;

namespace SageTIMSIntegration.Infrastructure.Data.SQLite
{
    public class QueueRepository
    {
        private readonly string _connectionString;
        private readonly ILogger<QueueRepository> _logger;

        public QueueRepository(string connectionString, ILogger<QueueRepository> logger)
        {
            _connectionString = connectionString;
            _logger = logger;
        }

        public async Task<List<QueuedTransaction>> GetPendingTransactions(int batchSize, int maxRetries = 3)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            // Modified query to only check for Pending status, not retry count
            const string sql = @"
    SELECT 
        Id, DocumentId, DocumentType, DeviceId,
        Status, CreatedAt, UpdatedAt, RetryCount,
        Data, ErrorMessage, DocumentNumber
    FROM TransactionQueue
    WHERE Status = 'Pending'
    ORDER BY 
        CreatedAt ASC,  -- Process older transactions first
        RetryCount DESC -- But prioritize retried transactions within the same creation time
    LIMIT @BatchSize";

            var transactions = new List<QueuedTransaction>();

            using var command = new SqliteCommand(sql, connection);
            command.Parameters.AddWithValue("@BatchSize", batchSize);

            // We still keep the parameter in code for compatibility but we no longer use it in the SQL query
            command.Parameters.AddWithValue("@MaxRetries", maxRetries);

            _logger.LogInformation("Querying for pending transactions with batch size {BatchSize}, ignoring retry count",
                batchSize);

            try
            {
                using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    try
                    {
                        string dataJson = reader.GetString(8);
                        var transaction = new QueuedTransaction
                        {
                            Id = reader.GetInt32(0),
                            DocumentId = reader.GetInt32(1),
                            DocumentType = Enum.Parse<DocumentType>(reader.GetString(2)),
                            DeviceId = reader.GetString(3),
                            Status = Enum.Parse<TransactionStatus>(reader.GetString(4)),
                            CreatedAt = reader.GetDateTime(5),
                            UpdatedAt = reader.IsDBNull(6) ? null : reader.GetDateTime(6),
                            RetryCount = reader.IsDBNull(7) ? 0 : reader.GetInt32(7),
                            Data = JsonSerializer.Deserialize<InvoiceData>(dataJson),
                            ErrorMessage = reader.IsDBNull(9) ? null : reader.GetString(9),
                            DocumentNumber = reader.IsDBNull(10) ? null : reader.GetString(10)
                        };

                        _logger.LogInformation(
                            "Found pending transaction in SQLite - Id: {Id}, DocumentId: {DocumentId}, Status: {Status}, RetryCount: {RetryCount}",
                            transaction.Id,
                            transaction.DocumentId,
                            transaction.Status,
                            transaction.RetryCount);

                        transactions.Add(transaction);
                    }
                    catch (Exception ex)
                    {
                        // Log error but continue processing other transactions
                        _logger.LogError(ex, "Error parsing transaction data from SQLite");
                    }
                }

                _logger.LogInformation("Retrieved {Count} pending transactions from SQLite", transactions.Count);
                return transactions;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error executing query for pending transactions");
                throw;
            }
        }
        // Modify the GetTransactionById method in QueueRepository.cs
        public async Task<QueuedTransaction> GetTransactionById(int documentId)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            // Log the query request
            _logger.LogInformation("Getting transaction with DocumentId: {DocumentId}", documentId);

            const string sql = @"
        SELECT 
            Id, DocumentId, DocumentType, DeviceId,
            Status, CreatedAt, UpdatedAt, RetryCount,
            Data, ErrorMessage, DocumentNumber
        FROM TransactionQueue
        WHERE DocumentId = @DocumentId";

            using var command = new SqliteCommand(sql, connection);
            command.Parameters.AddWithValue("@DocumentId", documentId);

            try
            {
                using var reader = await command.ExecuteReaderAsync();
                if (await reader.ReadAsync())
                {
                    var transaction = new QueuedTransaction
                    {
                        Id = reader.GetInt32(0),
                        DocumentId = reader.GetInt32(1),
                        DocumentType = Enum.Parse<DocumentType>(reader.GetString(2)),
                        DeviceId = reader.GetString(3),
                        Status = Enum.Parse<TransactionStatus>(reader.GetString(4)),
                        CreatedAt = reader.GetDateTime(5),
                        UpdatedAt = reader.IsDBNull(6) ? null : reader.GetDateTime(6),
                        RetryCount = reader.IsDBNull(7) ? 0 : reader.GetInt32(7),
                        Data = JsonSerializer.Deserialize<InvoiceData>(reader.GetString(8)),
                        ErrorMessage = reader.IsDBNull(9) ? null : reader.GetString(9),
                        DocumentNumber = reader.IsDBNull(10) ? null : reader.GetString(10)
                    };

                    _logger.LogInformation("Found transaction in SQLite - Id: {Id}, DocumentId: {DocumentId}, Status: {Status}",
                        transaction.Id, transaction.DocumentId, transaction.Status);

                    return transaction;
                }

                _logger.LogWarning("No transaction found with DocumentId: {DocumentId}", documentId);
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error executing query for transaction with DocumentId {DocumentId}: {ErrorMessage}",
                    documentId, ex.Message);
                throw;
            }
        }
        // Add this to QueueRepository.cs
        public async Task EnqueueTransaction(QueuedTransaction transaction)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            // Log incoming transaction data
            _logger.LogInformation(
                "QueueRepository - Enqueueing transaction - DocumentId: {DocumentId}, DocumentNumber: '{DocumentNumber}', DocumentType: {DocumentType}, DeviceId: '{DeviceId}', Status: {Status}",
                transaction.DocumentId,
                transaction.DocumentNumber ?? "NULL",
                transaction.DocumentType,
                transaction.DeviceId ?? "NULL",
                transaction.Status);

            // Changed INSERT to INSERT OR REPLACE to handle existing records
            const string sql = @"
        INSERT OR REPLACE INTO TransactionQueue (
            DocumentId, DocumentType, DeviceId,
            Status, CreatedAt, Data, DocumentNumber
        ) VALUES (
            @DocumentId, @DocumentType, @DeviceId,
            @Status, @CreatedAt, @Data, @DocumentNumber
        )";

            using var command = new SqliteCommand(sql, connection);

            // Log each parameter binding with value
            _logger.LogInformation("Setting SQL parameter @DocumentId = {Value}", transaction.DocumentId);
            command.Parameters.AddWithValue("@DocumentId", transaction.DocumentId);

            _logger.LogInformation("Setting SQL parameter @DocumentType = {Value}", transaction.DocumentType.ToString());
            command.Parameters.AddWithValue("@DocumentType", transaction.DocumentType.ToString());

            _logger.LogInformation("Setting SQL parameter @DeviceId = {Value}", transaction.DeviceId ?? "NULL");
            command.Parameters.AddWithValue("@DeviceId", transaction.DeviceId ?? string.Empty); // Handle null DeviceId

            _logger.LogInformation("Setting SQL parameter @Status = {Value}", TransactionStatus.Pending.ToString());
            command.Parameters.AddWithValue("@Status", TransactionStatus.Pending.ToString());

            _logger.LogInformation("Setting SQL parameter @CreatedAt = {Value}", DateTime.UtcNow);
            command.Parameters.AddWithValue("@CreatedAt", DateTime.UtcNow);

            string dataJson = JsonSerializer.Serialize(transaction.Data);
            _logger.LogInformation("Setting SQL parameter @Data length = {Length} characters", dataJson?.Length ?? 0);
            command.Parameters.AddWithValue("@Data", dataJson);

            _logger.LogInformation("Setting SQL parameter @DocumentNumber = {Value}", transaction.DocumentNumber ?? "NULL");
            command.Parameters.AddWithValue("@DocumentNumber", transaction.DocumentNumber ?? string.Empty); // Handle null DocumentNumber

            // Execute the command with try-catch to get more specific error
            try
            {
                await command.ExecuteNonQueryAsync();
                _logger.LogInformation("Successfully inserted or replaced transaction for DocumentId: {DocumentId}", transaction.DocumentId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "SQL error while inserting transaction - DocumentId: {DocumentId}, Error details: {ErrorMessage}",
                    transaction.DocumentId, ex.Message);
                throw;
            }
        }
        public async Task UpdateTransactionStatus(int transactionId, TransactionStatus status, string errorMessage = null)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            // Check current retry count
            int currentRetryCount = 0;
            using (var checkCommand = new SqliteCommand(
                "SELECT RetryCount FROM TransactionQueue WHERE Id = @TransactionId", connection))
            {
                checkCommand.Parameters.AddWithValue("@TransactionId", transactionId);
                var result = await checkCommand.ExecuteScalarAsync();
                if (result != null && result != DBNull.Value)
                {
                    currentRetryCount = Convert.ToInt32(result);
                }
            }

            // Log the retry count update
            _logger.LogInformation(
                "Updating transaction {TransactionId} status to {Status}, current retry count: {CurrentRetryCount}",
                transactionId, status, currentRetryCount);

            const string sql = @"
        UPDATE TransactionQueue 
        SET 
            Status = @Status,
            UpdatedAt = @UpdatedAt,
            RetryCount = CASE 
                WHEN @Status = 'Pending' AND @IsRetry = 1 THEN @CurrentRetryCount + 1
                ELSE @CurrentRetryCount
            END,
            ErrorMessage = @ErrorMessage
        WHERE Id = @TransactionId";

            using var command = new SqliteCommand(sql, connection);
            command.Parameters.AddWithValue("@TransactionId", transactionId);
            command.Parameters.AddWithValue("@Status", status.ToString());
            command.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow);
            command.Parameters.AddWithValue("@ErrorMessage", errorMessage as object ?? DBNull.Value);
            command.Parameters.AddWithValue("@CurrentRetryCount", currentRetryCount);
            command.Parameters.AddWithValue("@IsRetry", status == TransactionStatus.Pending ? 1 : 0);

            await command.ExecuteNonQueryAsync();

            // Log the update
            _logger.LogInformation(
                "Updated transaction {TransactionId} status to {Status}, new retry count: {NewRetryCount}",
                transactionId, status, status == TransactionStatus.Pending ? currentRetryCount + 1 : currentRetryCount);
        }
        public async Task<List<QueuedTransaction>> GetFailedTransactions(DateTime since)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
        SELECT 
            Id, DocumentId, DocumentType, DeviceId,
            Status, CreatedAt, UpdatedAt, RetryCount,
            Data, ErrorMessage, DocumentNumber
        FROM TransactionQueue
        WHERE Status = 'Failed'  -- Explicitly look for Failed status
        AND CreatedAt >= @Since
        ORDER BY CreatedAt DESC";

            var transactions = new List<QueuedTransaction>();

            using var command = new SqliteCommand(sql, connection);
            command.Parameters.AddWithValue("@Since", since);

            _logger.LogInformation("Querying for failed transactions since {Since}", since);

            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var transaction = new QueuedTransaction
                {
                    Id = reader.GetInt32(0),
                    DocumentId = reader.GetInt32(1),
                    DocumentType = Enum.Parse<DocumentType>(reader.GetString(2)),
                    DeviceId = reader.GetString(3),
                    Status = Enum.Parse<TransactionStatus>(reader.GetString(4)),
                    CreatedAt = reader.GetDateTime(5),
                    UpdatedAt = reader.IsDBNull(6) ? null : reader.GetDateTime(6),
                    RetryCount = reader.IsDBNull(7) ? 0 : reader.GetInt32(7),
                    Data = JsonSerializer.Deserialize<InvoiceData>(reader.GetString(8)),
                    ErrorMessage = reader.IsDBNull(9) ? null : reader.GetString(9),
                    DocumentNumber = reader.IsDBNull(10) ? null : reader.GetString(10)
                };

                _logger.LogInformation("Found failed transaction - Id: {Id}, DocumentId: {DocumentId}, RetryCount: {RetryCount}, ErrorMessage: {ErrorMessage}",
                    transaction.Id, transaction.DocumentId, transaction.RetryCount, transaction.ErrorMessage);

                transactions.Add(transaction);
            }

            _logger.LogInformation("Retrieved {Count} failed transactions", transactions.Count);
            return transactions;
        }
        public async Task<(List<QueuedTransaction> Transactions, int TotalCount)> GetFilteredTransactions(
     string status,
     string deviceId,
     DateTime? startDate,
     DateTime? endDate,
     int page = 1,
     int pageSize = 50)
        {
            using var connection = new SqliteConnection(_connectionString);
            try
            {
                _logger.LogInformation("Opening database connection");
                await connection.OpenAsync();
                _logger.LogInformation("Database connection opened successfully");

                var whereConditions = new List<string>();
                var parameters = new List<(string Name, object Value)>();

                // Build where conditions
                if (!string.IsNullOrEmpty(status))
                {
                    whereConditions.Add("Status = @Status");
                    parameters.Add(("@Status", status));
                    _logger.LogInformation("Added filter condition: Status = {Status}", status);
                }

                if (!string.IsNullOrEmpty(deviceId))
                {
                    whereConditions.Add("DeviceId = @DeviceId");
                    parameters.Add(("@DeviceId", deviceId));
                    _logger.LogInformation("Added filter condition: DeviceId = {DeviceId}", deviceId);
                }

                if (startDate.HasValue)
                {
                    whereConditions.Add("CreatedAt >= @StartDate");
                    parameters.Add(("@StartDate", startDate.Value));
                    _logger.LogInformation("Added filter condition: CreatedAt >= {StartDate}", startDate);
                }

                if (endDate.HasValue)
                {
                    whereConditions.Add("CreatedAt <= @EndDate");
                    parameters.Add(("@EndDate", endDate.Value));
                    _logger.LogInformation("Added filter condition: CreatedAt <= {EndDate}", endDate);
                }

                var whereClause = whereConditions.Count > 0
                    ? "WHERE " + string.Join(" AND ", whereConditions)
                    : string.Empty;

                // Get total count
                var countSql = $@"
            SELECT COUNT(*)
            FROM TransactionQueue
            {whereClause}";

                _logger.LogInformation("Executing count SQL: {SQL}", countSql);
                _logger.LogInformation("SQL parameters: {@Parameters}",
                    parameters.Select(p => new { Name = p.Name, Value = p.Value }));

                using var countCommand = new SqliteCommand(countSql, connection);
                countCommand.CommandTimeout = 30; // Set timeout to 30 seconds

                foreach (var param in parameters)
                {
                    countCommand.Parameters.AddWithValue(param.Name, param.Value);
                }

                _logger.LogInformation("Executing count query");
                var totalCount = Convert.ToInt32(await countCommand.ExecuteScalarAsync());
                _logger.LogInformation("Count query completed, returned {Count} total records", totalCount);

                // Get paginated results
                var sql = $@"
            SELECT 
                Id, DocumentId, DocumentType, DeviceId,
                Status, CreatedAt, UpdatedAt, RetryCount,
                Data, ErrorMessage, DocumentNumber
            FROM TransactionQueue
            {whereClause}
            ORDER BY CreatedAt DESC
            LIMIT @PageSize OFFSET @Offset";

                _logger.LogInformation("Executing data SQL: {SQL}", sql);
                _logger.LogInformation("Pagination parameters: PageSize={PageSize}, Offset={Offset}",
                    pageSize, (page - 1) * pageSize);

                var transactions = new List<QueuedTransaction>();

                using var command = new SqliteCommand(sql, connection);
                command.CommandTimeout = 30; // Set timeout to 30 seconds

                foreach (var param in parameters)
                {
                    command.Parameters.AddWithValue(param.Name, param.Value);
                }
                command.Parameters.AddWithValue("@PageSize", pageSize);
                command.Parameters.AddWithValue("@Offset", (page - 1) * pageSize);

                _logger.LogInformation("Executing data query");
                using var reader = await command.ExecuteReaderAsync();
                _logger.LogInformation("Data query executed, reading results");

                int rowCount = 0;
                while (await reader.ReadAsync())
                {
                    rowCount++;
                    _logger.LogDebug("Reading row {RowNumber}", rowCount);

                    try
                    {
                        string dataJson = reader.IsDBNull(8) ? null : reader.GetString(8);
                        var transaction = new QueuedTransaction
                        {
                            Id = reader.GetInt32(0),
                            DocumentId = reader.GetInt32(1),
                            DocumentType = Enum.Parse<DocumentType>(reader.GetString(2)),
                            DeviceId = reader.IsDBNull(3) ? null : reader.GetString(3),
                            Status = Enum.Parse<TransactionStatus>(reader.GetString(4)),
                            CreatedAt = reader.GetDateTime(5),
                            UpdatedAt = reader.IsDBNull(6) ? null : reader.GetDateTime(6),
                            RetryCount = reader.IsDBNull(7) ? 0 : reader.GetInt32(7),
                            Data = dataJson != null ? JsonSerializer.Deserialize<InvoiceData>(dataJson) : null,
                            ErrorMessage = reader.IsDBNull(9) ? null : reader.GetString(9),
                            DocumentNumber = reader.IsDBNull(10) ? null : reader.GetString(10)
                        };

                        _logger.LogDebug("Successfully parsed transaction Id={Id}, DocumentId={DocumentId}, Status={Status}",
                            transaction.Id, transaction.DocumentId, transaction.Status);

                        transactions.Add(transaction);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error parsing transaction data at row {RowNumber}", rowCount);
                        // Continue to next row instead of failing the entire query
                    }
                }

                _logger.LogInformation("Successfully read {Count} transactions from database", transactions.Count);
                return (transactions, totalCount);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Database error in GetFilteredTransactions: {Message}", ex.Message);
                // Re-throw to be handled by caller
                throw;
            }
            finally
            {
                if (connection.State == System.Data.ConnectionState.Open)
                {
                    _logger.LogInformation("Closing database connection");
                    connection.Close();
                }
            }
        }

        public async Task CleanupOldTransactions(int daysToKeep)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                DELETE FROM TransactionQueue
                WHERE Status IN ('Completed', 'Failed')
                AND CreatedAt < @CutoffDate";

            using var command = new SqliteCommand(sql, connection);
            command.Parameters.AddWithValue("@CutoffDate", DateTime.UtcNow.AddDays(-daysToKeep));

            await command.ExecuteNonQueryAsync();
        }

        public async Task<QueueStatistics> GetQueueStatistics(DateTime? startDate = null, DateTime? endDate = null)
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                SELECT 
                    Status,
                    COUNT(*) as Count,
                    AVG(CASE 
                        WHEN UpdatedAt IS NOT NULL 
                        THEN ROUND((JULIANDAY(UpdatedAt) - JULIANDAY(CreatedAt)) * 86400) 
                        ELSE NULL 
                    END) as AvgProcessingTime
                FROM TransactionQueue
                WHERE (@StartDate IS NULL OR CreatedAt >= @StartDate)
                AND (@EndDate IS NULL OR CreatedAt <= @EndDate)
                GROUP BY Status";

            var stats = new QueueStatistics
            {
                StatusCounts = new Dictionary<TransactionStatus, int>(),
                AverageProcessingTimes = new Dictionary<TransactionStatus, double>(),
                FailuresByDevice = new Dictionary<string, int>()
            };

            using var command = new SqliteCommand(sql, connection);
            command.Parameters.AddWithValue("@StartDate", startDate as object ?? DBNull.Value);
            command.Parameters.AddWithValue("@EndDate", endDate as object ?? DBNull.Value);

            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var status = Enum.Parse<TransactionStatus>(reader.GetString(0));
                var count = reader.GetInt32(1);
                var avgTime = reader.IsDBNull(2) ? 0 : reader.GetDouble(2);

                stats.StatusCounts[status] = count;
                stats.AverageProcessingTimes[status] = avgTime;
            }

            // Calculate additional statistics
            stats.TotalPending = stats.StatusCounts.GetValueOrDefault(TransactionStatus.Pending, 0);
            stats.TotalProcessed = stats.StatusCounts.GetValueOrDefault(TransactionStatus.Completed, 0);
            stats.TotalFailed = stats.StatusCounts.GetValueOrDefault(TransactionStatus.Failed, 0);

            // Get failures by device
            const string deviceSql = @"
                SELECT DeviceId, COUNT(*) as FailureCount
                FROM TransactionQueue
                WHERE Status = 'Failed'
                AND (@StartDate IS NULL OR CreatedAt >= @StartDate)
                AND (@EndDate IS NULL OR CreatedAt <= @EndDate)
                GROUP BY DeviceId";

            using var deviceCommand = new SqliteCommand(deviceSql, connection);
            deviceCommand.Parameters.AddWithValue("@StartDate", startDate as object ?? DBNull.Value);
            deviceCommand.Parameters.AddWithValue("@EndDate", endDate as object ?? DBNull.Value);

            using var deviceReader = await deviceCommand.ExecuteReaderAsync();
            while (await deviceReader.ReadAsync())
            {
                var deviceId = deviceReader.GetString(0);
                var failureCount = deviceReader.GetInt32(1);
                stats.FailuresByDevice[deviceId] = failureCount;
            }

            return stats;
        }
    }






    public class QueueStatistics
    {
        public Dictionary<TransactionStatus, int> StatusCounts { get; set; }
        public Dictionary<TransactionStatus, double> AverageProcessingTimes { get; set; }
        public Dictionary<string, int> FailuresByDevice { get; internal set; }
        public int TotalPending { get; internal set; }
        public int TotalProcessed { get; internal set; }
        public int TotalFailed { get; internal set; }
        public double AverageQueueTime { get; internal set; }
    }

    public enum TransactionStatus
    {
        Pending,
        Processing,
        Completed,
        Failed
    }

    public enum DocumentType
    {
        Invoice,
        CreditNote
    }

    public class QueuedTransaction
    {
        public int Id { get; set; }
        public int DocumentId { get; set; }
        public DocumentType DocumentType { get; set; }
        public string DocumentNumber { get; set; }
        public string DeviceId { get; set; }
        public TransactionStatus Status { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public int RetryCount { get; set; }
        public InvoiceData Data { get; set; }
        public string ErrorMessage { get; set; }
    }
}