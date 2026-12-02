using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Device;

namespace SageTIMSIntegration.API.Controllers
{
    [ApiController]
    [Route("api/v1/configuration")]
    //[Authorize]
    public class ConfigurationController : ControllerBase
    {
        private readonly ILogger<ConfigurationController> _logger;
        private readonly IConfigurationRepository _configRepo;

        public ConfigurationController(
            ILogger<ConfigurationController> logger,
            IConfigurationRepository configRepo)
        {
            _logger = logger;
            _configRepo = configRepo;
        }

        [HttpGet("system-settings")]
        public async Task<ActionResult<SystemSettings>> GetSystemSettings()
        {
            try
            {
                var settings = await _configRepo.GetSystemSettings();
                if (settings == null)
                {
                    return NotFound("System settings not found");
                }

                return Ok(settings);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving system settings");
                return StatusCode(500, "Error retrieving system settings");
            }
        }

        [HttpPut("system-settings")]
        //[Authorize(Roles = "Administrator")]
        public async Task<ActionResult<SystemSettings>> UpdateSystemSettings([FromBody] SystemSettings settings)
        {
            try
            {
                if (settings == null)
                {
                    return BadRequest("System settings cannot be null");
                }

                // Validate settings
                var validationErrors = ValidateSystemSettings(settings);
                if (validationErrors.Count > 0)
                {
                    return BadRequest(new { Errors = validationErrors });
                }

                await _configRepo.SaveSystemSettings(settings);

                return Ok(settings);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating system settings");
                return StatusCode(500, "Error updating system settings");
            }
        }

        // The GetSetting and UpdateSetting endpoints have been removed since they rely on
        // methods that don't exist in the IConfigurationRepository interface

        private List<string> ValidateSystemSettings(SystemSettings settings)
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

            return errors;
        }
    }
}