using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Models.Transaction;
using System.Collections.Generic;
using SageTIMSIntegration.Infrastructure.Services.ServicesManager;
using SageTIMSIntegration.Core.Interfaces;

namespace SageTIMSIntegration.API.Controllers
{
    [ApiController]
    [Route("api/v1/transactions")]
    public class TransactionController : ControllerBase
    {
        private readonly ILogger<TransactionController> _logger;
        private readonly IQueueManager _queueManager;
        private readonly IDeviceManager _deviceManager;

        public TransactionController(
            ILogger<TransactionController> logger,
            IQueueManager queueManager,
            IDeviceManager deviceManager)
        {
            _logger = logger;
            _queueManager = queueManager;
            _deviceManager = deviceManager;
        }

        [HttpGet]
        public async Task<ActionResult<PagedResult<QueuedTransaction>>> GetTransactions(
            [FromQuery] TransactionFilter filter)
        {
            try
            {
                var stats = await _queueManager.GetStatistics();
                var transactions = await _queueManager.GetFilteredTransactions(
                    filter.Status,
                    filter.DeviceId,
                    filter.StartDate,
                    filter.EndDate,
                    filter.Page,
                    filter.PageSize);

                return Ok(transactions);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving transactions");
                return StatusCode(500, "Error retrieving transactions");
            }
        }

        [HttpGet("{transactionId}")]
        public async Task<ActionResult<QueuedTransaction>> GetTransaction(int transactionId)
        {
            try
            {
                var transaction = await _queueManager.GetTransaction(transactionId);
                if (transaction == null)
                    return NotFound();

                return Ok(transaction);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving transaction {TransactionId}", transactionId);
                return StatusCode(500, "Error retrieving transaction");
            }
        }

        [HttpPost("retry")]
        public async Task<ActionResult> RetryFailedTransactions([FromBody] RetryRequest request)
        {
            try
            {
                if (request.Since.HasValue && request.Since.Value > DateTime.UtcNow)
                {
                    return BadRequest("Retry date cannot be in the future");
                }

                await _queueManager.RetryFailedTransactions(request.Since);

                return Ok(new { message = "Retry initiated successfully" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrying failed transactions");
                return StatusCode(500, "Error retrying failed transactions");
            }
        }

        [HttpGet("statistics")]
        public async Task<ActionResult<QueueStatistics>> GetStatistics(
            [FromQuery] DateTime? startDate,
            [FromQuery] DateTime? endDate)
        {
            try
            {
                var stats = await _queueManager.GetStatistics(startDate, endDate);
                return Ok(stats);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving transaction statistics");
                return StatusCode(500, "Error retrieving transaction statistics");
            }
        }

        
    }

    public class TransactionFilter
    {
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public string? Status { get; set; }
        public string? DeviceId { get; set; }
        public string? Location { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 50;
    }

    public class RetryRequest
    {
        public List<int> TransactionIds { get; set; }
        public DateTime? Since { get; set; }
    }

    public class PagedResult<T>
    {
        public List<T> Items { get; set; }
        public int TotalItems { get; set; }
        public int CurrentPage { get; set; }
        public int TotalPages { get; set; }
    }
}