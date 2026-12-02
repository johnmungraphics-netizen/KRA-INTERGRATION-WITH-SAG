using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;
using System.Diagnostics;
using System.Linq;
using static Microsoft.EntityFrameworkCore.DbLoggerCategory.Database;

namespace SageTIMSIntegration.Infrastructure.Data.SQLServer
{
    public class DatabaseContext
    {
        private readonly string _connectionString;
        private readonly ILogger<DatabaseContext> _logger;
        private readonly SystemSettings _settings;

        public DatabaseContext(
            string connectionString,
            ILogger<DatabaseContext> logger,
            SystemSettings settings)
        {
            _connectionString = connectionString;
            _logger = logger;
            _settings = settings;
        }

        public async Task<bool> TestConnection()
        {
            try
            {
                using var connection = new SqlConnection(_connectionString);
                await connection.OpenAsync();

                // Test query to verify database exists and is accessible
                const string testQuery = "SELECT DB_NAME() as DatabaseName";
                var dbName = await ExecuteScalarAsync<string>(testQuery);
                _logger.LogInformation("Successfully connected to SAGE database: {DatabaseName}", dbName);

                // Check required tables and features
                var validation = await ValidateDatabaseSetup(connection);
                if (!validation.IsValid)
                {
                    _logger.LogError("Database validation failed: {Errors}",
                        string.Join(", ", validation.Errors));
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to connect to SAGE database");
                return false;
            }
        }

        private async Task<(bool IsValid, List<string> Errors)> ValidateDatabaseSetup(SqlConnection connection)
        {
            var errors = new List<string>();

            // Check change tracking
            const string changeTrackingSql = @"
                SELECT 1 
                FROM sys.change_tracking_databases 
                WHERE database_id = DB_ID()";

            var hasChangeTracking = await ExecuteScalarAsync<int?>(changeTrackingSql, connection);
            if (!hasChangeTracking.HasValue)
            {
                errors.Add("Change tracking not enabled on database");
            }

            // Check required tables
            // Instead of using a parameterized query with IN clause
           // Check required tables
const string tablesQuery = @"
    SELECT TABLE_NAME 
    FROM INFORMATION_SCHEMA.TABLES 
    WHERE TABLE_NAME IN ('InvNum', '_btblInvoiceLines', '_tremolETRTransaction', '_tremolETRTransaction_History')";

            // Use the version without any parameters
            var tables = await ExecuteReaderAsync<string>(tablesQuery, connection,
                reader => reader.GetString(0), // Now this is clearly a mapper, not a parameter
                CommandType.Text);

            var tablesList = tables.ToList();
            if (!tablesList.Contains("InvNum"))
                errors.Add("InvNum table not found");
            if (!tablesList.Contains("_btblInvoiceLines"))
                errors.Add("_btblInvoiceLines table not found");
            if (!tablesList.Contains("_tremolETRTransaction"))
                errors.Add("_tremolETRTransaction table not found");
            if (!tablesList.Contains("_tremolETRTransaction_History"))
                errors.Add("_tremolETRTransaction_History table not found");

            // Check trigger
            const string triggerSql = @"
                SELECT 1 
                FROM sys.triggers 
                WHERE name = 'TR_InvNum_TremolFiscalQueue'";

            var hasTrigger = await ExecuteScalarAsync<int?>(triggerSql, connection);
            if (!hasTrigger.HasValue)
            {
                errors.Add("Fiscal queue trigger not found");
            }

            // Check stored procedures
            const string procSql = @"
                SELECT name
                FROM sys.procedures
                WHERE name LIKE 'Tremol_%'";

            var procedures = await ExecuteReaderAsync<string>(procSql, connection,
                reader => reader.GetString(0));

            var requiredProcs = new[]
            {
                "Tremol_GetPendingFiscalization",
                "Tremol_ValidateCreditNote",
                "Tremol_GetDocumentLines",
                "Tremol_UpdateFiscalizationResult"
            };

            foreach (var proc in requiredProcs)
            {
                if (!procedures.Contains(proc))
                {
                    errors.Add($"Required stored procedure '{proc}' not found");
                }
            }

            return (errors.Count == 0, errors);
        }

        public async Task<List<InvoiceData>> GetPendingDocumentsFromQueue(int batchSize = 50)
        {
            var timer = Stopwatch.StartNew();
            try
            {
                _logger.LogInformation("Fetching pending documents from queue. Batch size: {BatchSize}", batchSize);

                // Use the optimized stored procedure to get pending documents
                var documents = await ExecuteReaderAsync<InvoiceData>(
                    "Tremol_GetPendingFiscalization",
                    new { BatchSize = batchSize, MinimumFiscalizeDate = _settings.MinimumFiscalizeDate },
                    reader => new InvoiceData
                    {
                        Id = reader.GetInt32(reader.GetOrdinal("Id")),
                        InvoiceNumber = reader.IsDBNull(reader.GetOrdinal("InvoiceNumber")) ? null : reader.GetString(reader.GetOrdinal("InvoiceNumber")),
                        DocType = reader.GetInt32(reader.GetOrdinal("DocType")),
                        InvoiceDate = reader.GetDateTime(reader.GetOrdinal("InvoiceDate")),
                        TaxInclusive = reader.GetInt32(reader.GetOrdinal("TaxInclusive")) == 1,
                        ProcessingAttempts = reader.IsDBNull(reader.GetOrdinal("ProcessingAttempts"))?0: reader.GetInt32(reader.GetOrdinal("ProcessingAttempts")),
                        // Fix for decimal/float mismatch - use GetDecimal directly or Convert.ToDecimal with more flexibility
                        TotalExcl = reader.IsDBNull(reader.GetOrdinal("TotalExcl")) ? 0m : reader.GetDecimal(reader.GetOrdinal("TotalExcl")),
                        TotalTax = reader.IsDBNull(reader.GetOrdinal("TotalTax")) ? 0m : reader.GetDecimal(reader.GetOrdinal("TotalTax")),
                        TotalIncl = reader.IsDBNull(reader.GetOrdinal("TotalIncl")) ? 0m : reader.GetDecimal(reader.GetOrdinal("TotalIncl")),

                        Location = reader.IsDBNull(reader.GetOrdinal("Location")) ? null : reader.GetString(reader.GetOrdinal("Location")),
                        CustomerPIN = reader.IsDBNull(reader.GetOrdinal("CustomerPIN")) ? null : reader.GetString(reader.GetOrdinal("CustomerPIN")),
                        CustomerHSCode = reader.IsDBNull(reader.GetOrdinal("CustomerHSCode")) ? null : reader.GetString(reader.GetOrdinal("CustomerHSCode")),
                        CustomerName = reader.IsDBNull(reader.GetOrdinal("CustomerName")) ? null : reader.GetString(reader.GetOrdinal("CustomerName")),
                        iLinkedDocID = reader.IsDBNull(reader.GetOrdinal("iLinkedDocID")) ? null : (int?)reader.GetInt32(reader.GetOrdinal("iLinkedDocID")),
                        DeliveryNote = reader.IsDBNull(reader.GetOrdinal("DeliveryNote")) ? null : reader.GetString(reader.GetOrdinal("DeliveryNote")),
                        BaseCUIN = reader.IsDBNull(reader.GetOrdinal("BaseCUIN")) ? null : reader.GetString(reader.GetOrdinal("BaseCUIN")),
                        ETRTransactionId = reader.IsDBNull(reader.GetOrdinal("ETRTransactionId")) ? null : (int?)reader.GetInt32(reader.GetOrdinal("ETRTransactionId"))
                    },
                    CommandType.StoredProcedure);

                var results = new List<InvoiceData>();
                foreach (var doc in documents)
                {
                    _logger.LogInformation("Processing document from queue: {DocId}, Invoice: {InvoiceNumber}, Type: {DocType}, Date: {InvoiceDate}",
                        doc.Id, doc.InvoiceNumber, doc.DocType == 1 ? "Credit Note" : "Invoice", doc.InvoiceDate);

                    // Get line items using the stored procedure
                    doc.Lines = await GetDocumentLines(doc.Id);
                    results.Add(doc);
                }

                if (timer.ElapsedMilliseconds > 500)
                {
                    _logger.LogWarning("GetPendingDocumentsFromQueue exceeded time threshold: {Time}ms",
                        timer.ElapsedMilliseconds);
                }

                return results;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting pending documents from queue");
                throw;
            }
        }

        private async Task<List<InvoiceLine>> GetDocumentLines(int documentId)
        {
            try
            {
                var response = await ExecuteReaderAsync<InvoiceLine>(
                    "Tremol_GetDocumentLines",
                    new { DocumentId = documentId },
                    reader => new InvoiceLine
                    {
                        LineId = reader.GetInt64(reader.GetOrdinal("LineId")),
                        // Safely convert values with null checking
                        Quantity = reader.IsDBNull(reader.GetOrdinal("Quantity")) ? 0m : Convert.ToDecimal(reader[reader.GetOrdinal("Quantity")]),
                        UnitPrice = reader.IsDBNull(reader.GetOrdinal("UnitPrice")) ? 0m : Convert.ToDecimal(reader[reader.GetOrdinal("UnitPrice")]),
                        VATRate = reader.IsDBNull(reader.GetOrdinal("VATRate")) ? 0m : Convert.ToDecimal(reader[reader.GetOrdinal("VATRate")]),
                        DiscountPercentage = reader.IsDBNull(reader.GetOrdinal("DiscountPercentage")) ? 0m : Convert.ToDecimal(reader[reader.GetOrdinal("DiscountPercentage")]),
                        HSCode = reader.IsDBNull(reader.GetOrdinal("HSCode")) ? null : reader.GetString(reader.GetOrdinal("HSCode")),
                        ItemCode = reader.IsDBNull(reader.GetOrdinal("ItemCode")) ? null : reader.GetString(reader.GetOrdinal("ItemCode")),
                        ItemName = reader.IsDBNull(reader.GetOrdinal("ItemName")) ? null : reader.GetString(reader.GetOrdinal("ItemName")),
                        LineTotalExcl = reader.IsDBNull(reader.GetOrdinal("LineTotalExcl")) ? 0m : Convert.ToDecimal(reader[reader.GetOrdinal("LineTotalExcl")]),
                        LineTotalIncl = reader.IsDBNull(reader.GetOrdinal("LineTotalIncl")) ? 0m : Convert.ToDecimal(reader[reader.GetOrdinal("LineTotalIncl")]),
                        LineTaxAmount = reader.IsDBNull(reader.GetOrdinal("LineTaxAmount")) ? 0m : Convert.ToDecimal(reader[reader.GetOrdinal("LineTaxAmount")]),
                        UnitCost = reader.IsDBNull(reader.GetOrdinal("UnitCost")) ? 0m : Convert.ToDecimal(reader[reader.GetOrdinal("UnitCost")])
                    },
                    CommandType.StoredProcedure);

                var result = response.ToList();

                foreach (var line in result)
                {
                    // If LineTotalExcl is set correctly, use that for LineAmount
                    if (line.LineTotalExcl > 0)
                    {
                        line.LineAmount = line.LineTotalExcl;
                    }
                    // Otherwise, calculate it
                    else
                    {
                        decimal discountFactor = 1 - (line.DiscountPercentage / 100);
                        line.LineAmount = Math.Round(Math.Abs(line.Quantity) * line.UnitPrice * discountFactor, 2);

                        // Also calculate and set other total fields that might be needed elsewhere
                        line.LineTotalExcl = line.LineAmount;
                        line.LineTaxAmount = Math.Round(line.LineAmount * (line.VATRate / 100), 2);
                        line.LineTotalIncl = line.LineAmount + line.LineTaxAmount;

                        _logger.LogWarning("Calculated line totals for {ItemCode}: LineTotalExcl={LineTotalExcl}, LineTotalIncl={LineTotalIncl}",
                            line.ItemCode, line.LineTotalExcl, line.LineTotalIncl);
                    }
                }

                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting document lines for document {DocumentId}", documentId);
                throw;
            }
        }

        public async Task<CreditNoteValidationResult> ValidateAndGetBaseInvoice(int creditNoteId)
        {
            try
            {
                using var connection = new SqlConnection(_connectionString);
                await connection.OpenAsync();

                if (await StoredProcedureExists(connection, "Tremol_ValidateAndGetBaseInvoice"))
                {
                    using var command = new SqlCommand("Tremol_ValidateAndGetBaseInvoice", connection)
                    {
                        CommandType = CommandType.StoredProcedure
                    };
                    command.Parameters.AddWithValue("@CreditNoteId", creditNoteId);

                    using var reader = await command.ExecuteReaderAsync();
                    if (await reader.ReadAsync())
                    {
                        // Fix: Handle the IsValid field correctly - it might be a boolean or an integer
                        bool isValid;
                        int isValidOrdinal = reader.GetOrdinal("IsValid");

                        // Check the actual type of the field
                        if (reader.GetFieldType(isValidOrdinal) == typeof(bool))
                        {
                            isValid = reader.GetBoolean(isValidOrdinal);
                        }
                        else
                        {
                            // Assume it's an integer (0 or 1)
                            isValid = reader.GetInt32(isValidOrdinal) == 1;
                        }

                        return new CreditNoteValidationResult
                        {
                            IsValid = isValid,
                            ValidationMessage = reader.IsDBNull(reader.GetOrdinal("ValidationMessage")) ? null :
                                          reader.GetString(reader.GetOrdinal("ValidationMessage")),
                            BaseDeviceNo = reader.IsDBNull(reader.GetOrdinal("BaseDeviceNo")) ? null :
                                         reader.GetString(reader.GetOrdinal("BaseDeviceNo")),
                            BaseInvoiceId = reader.IsDBNull(reader.GetOrdinal("BaseInvoiceID")) ? 0 :
                                          reader.GetInt32(reader.GetOrdinal("BaseInvoiceID")),
                            BaseCUIN = reader.IsDBNull(reader.GetOrdinal("BaseCUIN")) ? null :
                                     reader.GetString(reader.GetOrdinal("BaseCUIN")),
                            BaseLocation = reader.IsDBNull(reader.GetOrdinal("BaseLocation")) ? null :
                                         reader.GetString(reader.GetOrdinal("BaseLocation")),
                            BaseInvoiceDate = reader.IsDBNull(reader.GetOrdinal("BaseInvoiceDate")) ? null :
                                            (DateTime?)reader.GetDateTime(reader.GetOrdinal("BaseInvoiceDate"))
                        };
                    }

                    // No results
                    return new CreditNoteValidationResult
                    {
                        IsValid = false,
                        ValidationMessage = "Failed to validate credit note (no result returned)"
                    };
                }

                // Fall back to separate methods when new procedure isn't available
                var validationResult = await ValidateCreditNote(creditNoteId);
                var baseInvoiceInfo = await GetBaseInvoice(creditNoteId);

                return new CreditNoteValidationResult
                {
                    IsValid = validationResult.IsValid,
                    ValidationMessage = validationResult.Message,
                    BaseDeviceNo = validationResult.DeviceNo,
                    BaseInvoiceId = baseInvoiceInfo?.DocEntry ?? 0,
                    BaseCUIN = baseInvoiceInfo?.CUIN,
                    BaseLocation = baseInvoiceInfo?.Location
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error validating credit note {CreditNoteId}", creditNoteId);
                return new CreditNoteValidationResult
                {
                    IsValid = false,
                    ValidationMessage = $"Validation error: {ex.Message}"
                };
            }
        }

        // Update existing GetBaseInvoice method to use combined method when available
        public async Task<(int DocEntry, string CUIN, int iLinkedDocID, string Location)?> GetBaseInvoice(int creditNoteId)
        {
            try
            {
                // Use combined method if the procedure exists
                using var connection = new SqlConnection(_connectionString);
                await connection.OpenAsync();

                if (await StoredProcedureExists(connection, "Tremol_ValidateAndGetBaseInvoice"))
                {
                    var result = await ValidateAndGetBaseInvoice(creditNoteId);
                    return result.ToBaseInvoiceResult();
                }

                // Existing implementation (unchanged)
                // First try to get base invoice information from _tremolETRTransaction
                const string transactionSql = @"
                    SELECT 
                        t.BaseInvoiceID as DocEntry,
                        t.CUIN,
                        t.BaseInvoiceID as iLinkedDocID,
                        t.LocationCode as Location
                    FROM _tremolETRTransaction t
                    WHERE t.ERPDocumentID = @CreditNoteId
                    AND t.DocumentType = 'CREDITNOTE'";

                using var command = new SqlCommand(transactionSql, connection);
                command.Parameters.AddWithValue("@CreditNoteId", creditNoteId);

                using var reader = await command.ExecuteReaderAsync();
                if (await reader.ReadAsync())
                {
                    int docEntry = reader.IsDBNull(0) ? default : reader.GetInt32(0);
                    string cuin = reader.IsDBNull(1) ? null : reader.GetString(1);
                    int linkedDocId = reader.IsDBNull(2) ? default : reader.GetInt32(2);
                    string location = reader.IsDBNull(3) ? null : reader.GetString(3);

                    if (docEntry > 0 && !string.IsNullOrEmpty(cuin))
                    {
                        return (docEntry, cuin, linkedDocId, location);
                    }
                }

                // Fallback to original query if not found in transaction table
                const string sql = @"
                    SELECT 
                        CASE 
                            WHEN i.iLinkedDocID > 0 THEN i.iLinkedDocID
                            ELSE (
                                SELECT TOP 1 inv.AutoIndex 
                                FROM InvNum inv 
                                WHERE inv.InvNumber = i.DeliveryNote 
                                AND inv.DocType IN (4, 6)  
                            )
                        END as DocEntry,
                        CASE 
                            WHEN i.iLinkedDocID > 0 THEN (
                                SELECT inv.ucIDSOrdTaxReceiptNo 
                                FROM InvNum inv 
                                WHERE inv.AutoIndex = i.iLinkedDocID
                            )
                            WHEN i.ucIDCrnTaxInvoiceNo IS NOT NULL AND i.ucIDCrnTaxInvoiceNo <> '' THEN i.ucIDCrnTaxInvoiceNo
                            ELSE (
                                SELECT TOP 1 inv.ucIDSOrdTaxReceiptNo 
                                FROM InvNum inv 
                                WHERE inv.InvNumber = i.DeliveryNote 
                                AND inv.DocType IN (4, 6)  
                            )
                        END as CUIN,
                        i.iLinkedDocID,
                        CASE
                            WHEN i.iLinkedDocID > 0 THEN (
                                SELECT inv.ulIDSOrdOrdLocation
                                FROM InvNum inv
                                WHERE inv.AutoIndex = i.iLinkedDocID
                            )
                            ELSE (
                                SELECT TOP 1 inv.ulIDSOrdOrdLocation
                                FROM InvNum inv
                                WHERE inv.InvNumber = i.DeliveryNote
                                AND inv.DocType IN (4, 6)  
                            )
                        END as Location
                    FROM InvNum i
                    WHERE i.AutoIndex = @CreditNoteId
                    AND i.DocType = 1";

                // Close previous reader before opening a new one on the same connection
                reader.Close();
                
                command.CommandText = sql;
                
                using var fallbackReader = await command.ExecuteReaderAsync();
                if (await fallbackReader.ReadAsync())
                {
                    int docEntry = fallbackReader.IsDBNull(0) ? default : fallbackReader.GetInt32(0);
                    string cuin = fallbackReader.IsDBNull(1) ? null : fallbackReader.GetString(1);
                    int linkedDocId = fallbackReader.IsDBNull(2) ? default : fallbackReader.GetInt32(2);
                    string location = fallbackReader.IsDBNull(3) ? null : fallbackReader.GetString(3);
                    
                    return (docEntry, cuin, linkedDocId, location);
                }
                
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting base invoice for credit note {CreditNoteId}", creditNoteId);
                throw;
            }
        }

        // Update existing ValidateCreditNote method to use combined method when available
        public async Task<(bool IsValid, string Message, string DeviceNo)> ValidateCreditNote(int creditNoteId)
        {
            try
            {
                // Use combined method if the procedure exists
                using var connection = new SqlConnection(_connectionString);
                await connection.OpenAsync();
                
                if (await StoredProcedureExists(connection, "Tremol_ValidateAndGetBaseInvoice"))
                {
                    var result = await ValidateAndGetBaseInvoice(creditNoteId);
                    return result.ToValidationResult();
                }

                // First try the optimized procedure if it exists
                if (await StoredProcedureExists(connection, "Tremol_ValidateCreditNoteComplete"))
                {
                    using var command = new SqlCommand("Tremol_ValidateCreditNoteComplete", connection)
                    {
                        CommandType = CommandType.StoredProcedure
                    };
                    command.Parameters.AddWithValue("@CreditNoteId", creditNoteId);
                    
                    using var reader = await command.ExecuteReaderAsync();
                    if (await reader.ReadAsync())
                    {
                        bool isValid = reader.GetInt32(reader.GetOrdinal("IsValid")) == 1;
                        string message = reader.IsDBNull(reader.GetOrdinal("ValidationMessage")) ? null : 
                                      reader.GetString(reader.GetOrdinal("ValidationMessage"));
                        string deviceNo = reader.IsDBNull(reader.GetOrdinal("BaseInvoiceDevice")) ? null : 
                                       reader.GetString(reader.GetOrdinal("BaseInvoiceDevice"));
                        
                        return (isValid, message, deviceNo);
                    }
                    
                    return (false, "Validation failed: No result returned", null);
                }

                // Fallback to original procedure
                using var fallbackCommand = new SqlCommand("Tremol_ValidateCreditNote", connection)
                {
                    CommandType = CommandType.StoredProcedure
                };
                fallbackCommand.Parameters.AddWithValue("@CreditNoteId", creditNoteId);
                
                using var fallbackReader = await fallbackCommand.ExecuteReaderAsync();
                if (await fallbackReader.ReadAsync())
                {
                    bool isValid = fallbackReader.GetInt32(fallbackReader.GetOrdinal("IsValid")) == 1;
                    string message = fallbackReader.IsDBNull(fallbackReader.GetOrdinal("ValidationMessage")) ? null : 
                                  fallbackReader.GetString(fallbackReader.GetOrdinal("ValidationMessage"));
                    string deviceNo = fallbackReader.IsDBNull(fallbackReader.GetOrdinal("BaseInvoiceDevice")) ? null : 
                                   fallbackReader.GetString(fallbackReader.GetOrdinal("BaseInvoiceDevice"));
                    
                    return (isValid, message, deviceNo);
                }
                
                return (false, "Validation failed: No result returned", null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error validating credit note {CreditNoteId}", creditNoteId);
                return (false, $"Validation error: {ex.Message}", null);
            }
        }

        private async Task<bool> StoredProcedureExists(SqlConnection connection, string procedureName)
        {
            string sql = "SELECT COUNT(*) FROM sys.procedures WHERE name = @name";
            using var command = new SqlCommand(sql, connection);
            command.Parameters.AddWithValue("@name", procedureName);
            
            var result = await command.ExecuteScalarAsync();
            return Convert.ToInt32(result) > 0;
        }
    










      
        public async Task UpdateFiscalizationResult(int docEntry, FiscalResult result)
        {
            if (result == null)
                throw new ArgumentNullException(nameof(result));

            if (string.IsNullOrEmpty(result.CUIN))
                throw new ArgumentException("CUIN is required", nameof(result));

            if (string.IsNullOrEmpty(result.QRCodePath))
                throw new ArgumentException("QRCodePath is required", nameof(result));

            try
            {
                // Use stored procedure to update fiscalization result
                var parameters = new
                {
                    DocumentId = docEntry,
                    CUIN = result.CUIN,
                    QRCodePath = result.QRCodePath,
                    DeviceSerial = result.DeviceSerial,
                    FiscalDateTime = result.FiscalDateTime,
                    ExclAmt = Convert.ToDecimal(result.TotalAmount) - Convert.ToDecimal(result.VATAmount),
                    VATAmt = result.VATAmount,
                    InclAmt = Convert.ToDecimal(result.TotalAmount),
                    TryNo = 1,
                    Remarks = result.ErrorMessage
                };

                await ExecuteNonQueryAsync(
                    "Tremol_UpdateFiscalizationResult",
                    parameters,
                    CommandType.StoredProcedure);

                _logger.LogInformation("Successfully updated fiscalization result for document {DocEntry}", docEntry);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating fiscalization result for document {DocEntry}", docEntry);
                throw;
            }
        }

        public async Task UpdateTransactionStatus(int transactionId, string status, string remarks = null)
        {
            try
            {
                await ExecuteNonQueryAsync(
                    "Tremol_UpdateTransactionStatus",
                    new
                    {
                        TransactionId = transactionId,                       
                        Status = status,
                        Remarks = remarks
                    },
                    CommandType.StoredProcedure);

                _logger.LogInformation("Updated transaction status for {TransactionId} to {Status}", transactionId, status);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating transaction status for transaction {TransactionId}", transactionId);
                throw;
            }
        }

        public async Task<(int MissingCount, int TotalCount, string Message)> CheckDocumentHSCodes(int documentId)
        {
            try
            {
                var results = await ExecuteReaderAsync<(int, int, string)>(
                    "Tremol_CheckDocumentHSCodes",
                    new { DocumentId = documentId },
                    reader => (
                        reader.GetInt32(reader.GetOrdinal("MissingHSCodes")),
                        reader.GetInt32(reader.GetOrdinal("TotalLines")),
                        reader.GetString(reader.GetOrdinal("ValidationMessage"))
                    ),
                    CommandType.StoredProcedure);

                return results.FirstOrDefault();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking HSCodes for document {DocumentId}", documentId);
                return (0, 0, $"HSCode check error: {ex.Message}");
            }
        }
        public async Task<long> GetCurrentChangeTrackingVersion()
        {
            return await ExecuteScalarAsync<long>("SELECT CHANGE_TRACKING_CURRENT_VERSION()");
        }

        public async Task<SystemHealth> CheckSystemHealth()
        {
            try
            {
                using var connection = new SqlConnection(_connectionString);
                await connection.OpenAsync();

                using var command = new SqlCommand("Tremol_CheckSystemHealth", connection)
                {
                    CommandType = CommandType.StoredProcedure
                };

                using var reader = await command.ExecuteReaderAsync();

                // Read database info
                DbInfo dbInfo = null;
                if (await reader.ReadAsync())
                {
                    dbInfo = new DbInfo
                    {
                        DatabaseName = reader.GetString(0),
                        ChangeTrackingStatus = reader.GetString(1),
                        // Change these from GetInt32 to GetInt64 for bigint values
                        MinValidVersion = reader.GetInt64(2),  // Changed from GetInt32
                        CurrentVersion = reader.GetInt64(3)    // Changed from GetInt32
                    };
                }

                // Next result set - partitions
                await reader.NextResultAsync();
                var partitions = new List<PartitionInfo>();
                while (await reader.ReadAsync())
                {
                    partitions.Add(new PartitionInfo
                    {
                        PartitionNumber = reader.GetInt32(0),
                        PartitionBoundary = reader.IsDBNull(1) ? (DateTime?)null : reader.GetDateTime(1),
                        RowCount = reader.GetInt64(2)
                    });
                }

                // Next result set - status distribution
                await reader.NextResultAsync();
                var statusDistribution = new List<StatusDistribution>();
                while (await reader.ReadAsync())
                {
                    statusDistribution.Add(new StatusDistribution
                    {
                        Status = reader.GetString(0),
                        Count = reader.GetInt32(1),
                        OldestTransaction = reader.IsDBNull(2) ? (DateTime?)null : reader.GetDateTime(2),
                        NewestTransaction = reader.IsDBNull(3) ? (DateTime?)null : reader.GetDateTime(3)
                    });
                }

                // Next result set - aged pending count
                await reader.NextResultAsync();
                int agedPending = 0;
                if (await reader.ReadAsync())
                {
                    agedPending = reader.GetInt32(0);
                }

                return new SystemHealth
                {
                    DatabaseInfo = dbInfo,
                    Partitions = partitions,
                    StatusDistribution = statusDistribution,
                    AgedPendingCount = agedPending
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking system health");
                throw;
            }
        }

        private async Task<bool> StoredProcedureExists(string procedureName)
        {
            const string sql = "SELECT COUNT(*) FROM sys.procedures WHERE name = @name";
            var count = await ExecuteScalarAsync<int>(sql, new { name = procedureName });
            return count > 0;
        }

        #region Helper Methods for Database Access

        private async Task<T> ExecuteScalarAsync<T>(string sql, object parameters = null, CommandType commandType = CommandType.Text)
        {
            using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();
            return await ExecuteScalarAsync<T>(sql, connection, parameters, commandType);
        }

        //private async Task<T> ExecuteScalarAsync<T>(string sql, SqlConnection connection, object parameters = null, CommandType commandType = CommandType.Text)
        //{
        //    using var command = CreateCommand(sql, connection, parameters, commandType);
        //    var result = await command.ExecuteScalarAsync();
        //    return (T)Convert.ChangeType(result, typeof(T));
        //}
        private async Task<T> ExecuteScalarAsync<T>(string sql, SqlConnection connection, object parameters = null, CommandType commandType = CommandType.Text)
        {
            using var command = CreateCommand(sql, connection, parameters, commandType);
            var result = await command.ExecuteScalarAsync();

            // Handle null result
            if (result == null || result == DBNull.Value)
            {
                return default(T);
            }

            // Handle nullable types
            Type targetType = typeof(T);
            if (targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(Nullable<>))
            {
                targetType = Nullable.GetUnderlyingType(targetType);
            }

            return (T)Convert.ChangeType(result, targetType);
        }
        private async Task<int> ExecuteNonQueryAsync(string sql, object parameters = null, CommandType commandType = CommandType.Text)
        {
            using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();
            using var command = CreateCommand(sql, connection, parameters, commandType);
            return await command.ExecuteNonQueryAsync();
        }

        private async Task<IEnumerable<T>> ExecuteReaderAsync<T>(string sql, SqlConnection connection, Func<SqlDataReader, T> mapper, CommandType commandType = CommandType.Text)
        {
            // No parameters version - use this for the query that's failing
            using var command = new SqlCommand(sql, connection)
            {
                CommandType = commandType
            };

            using var reader = await command.ExecuteReaderAsync();

            var results = new List<T>();
            while (await reader.ReadAsync())
            {
                results.Add(mapper(reader));
            }

            return results;
        }

        private async Task<IEnumerable<T>> ExecuteReaderAsync<T>(string sql, object parameters, Func<SqlDataReader, T> mapper, CommandType commandType = CommandType.Text)
        {
            using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();

            // Version with parameters - separate from the mapper
            using var command = new SqlCommand(sql, connection)
            {
                CommandType = commandType
            };

            // Handle parameters properly
            if (parameters != null)
            {
                foreach (var prop in parameters.GetType().GetProperties())
                {
                    var value = prop.GetValue(parameters);
                    command.Parameters.AddWithValue($"@{prop.Name}", value ?? DBNull.Value);
                }
            }

            using var reader = await command.ExecuteReaderAsync();

            var results = new List<T>();
            while (await reader.ReadAsync())
            {
                results.Add(mapper(reader));
            }

            return results;
        }
        private SqlCommand CreateCommand(string sql, SqlConnection connection, object parameters = null, CommandType commandType = CommandType.Text)
        {
            var command = new SqlCommand(sql, connection)
            {
                CommandType = commandType
            };

            if (parameters != null)
            {
                // Check if parameters is an anonymous type (most common case)
                if (parameters.GetType().Name.Contains("AnonymousType"))
                {
                    foreach (var prop in parameters.GetType().GetProperties())
                    {
                        var value = prop.GetValue(parameters);

                        // Skip properties that might contain SqlRetryLogicProvider
                        if (value != null && value.GetType().FullName.Contains("SqlRetryLogicProvider"))
                        {
                            continue;
                        }

                        // Handle null values properly
                        if (value == null)
                        {
                            command.Parameters.AddWithValue($"@{prop.Name}", DBNull.Value);
                        }
                        else
                        {
                            command.Parameters.AddWithValue($"@{prop.Name}", value);
                        }
                    }
                }
                // If it's a dictionary
                else if (parameters is IDictionary<string, object> paramsDict)
                {
                    foreach (var kvp in paramsDict)
                    {
                        if (kvp.Value == null)
                        {
                            command.Parameters.AddWithValue($"@{kvp.Key}", DBNull.Value);
                        }
                        else if (kvp.Value.GetType().FullName.Contains("SqlRetryLogicProvider"))
                        {
                            continue;
                        }
                        else
                        {
                            command.Parameters.AddWithValue($"@{kvp.Key}", kvp.Value);
                        }
                    }
                }
            }

            return command;
        }
        #endregion

        #region Supporting Classes

        public class SystemHealth
        {
            public DbInfo DatabaseInfo { get; set; }
            public List<PartitionInfo> Partitions { get; set; }
            public List<StatusDistribution> StatusDistribution { get; set; }
            public int AgedPendingCount { get; set; }
        }

        public class DbInfo
        {
            public string DatabaseName { get; set; }
            public string ChangeTrackingStatus { get; set; }
            public long MinValidVersion { get; set; }
            public long CurrentVersion { get; set; }
        }

        public class PartitionInfo
        {
            public Int32 PartitionNumber { get; set; }
            public DateTime? PartitionBoundary { get; set; }
            public Int64 RowCount { get; set; }
        }

        public class StatusDistribution
        {
            public string Status { get; set; }
            public int Count { get; set; }
            public DateTime? OldestTransaction { get; set; }
            public DateTime? NewestTransaction { get; set; }
        }
        // Add this class to the namespace - it doesn't need to be in a separate file
    public class CreditNoteValidationResult
    {
        public bool IsValid { get; set; }
        public string ValidationMessage { get; set; }
        public string BaseDeviceNo { get; set; }
        public int BaseInvoiceId { get; set; }
        public string BaseCUIN { get; set; }
        public string BaseLocation { get; set; }
        public DateTime? BaseInvoiceDate { get; set; }
        
        // Helper method to create a tuple result compatible with GetBaseInvoice
        public (int DocEntry, string CUIN, int iLinkedDocID, string Location)? ToBaseInvoiceResult()
        {
            if (BaseInvoiceId <= 0)
                return null;
                
            return (
                DocEntry: BaseInvoiceId,
                CUIN: BaseCUIN ?? string.Empty,
                iLinkedDocID: BaseInvoiceId,
                Location: BaseLocation ?? string.Empty
            );
        }
        
        // Helper method to create a tuple result compatible with ValidateCreditNote
        public (bool IsValid, string Message, string DeviceNo) ToValidationResult()
        {
            return (IsValid, ValidationMessage, BaseDeviceNo);
        }
    }
        #endregion
    }
}