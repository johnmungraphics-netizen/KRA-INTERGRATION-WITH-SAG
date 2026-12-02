using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Infrastructure.Exceptions;

namespace SageTIMSIntegration.Infrastructure.Services.ServicesManager
{
    public class RetryManager
    {
        private readonly ILogger<RetryManager> _logger;
        private readonly RetryPolicy _policy;

        public class RetryPolicy
        {
            public int MaxAttempts { get; set; } = 4;
            public TimeSpan InitialDelay { get; set; } = TimeSpan.FromSeconds(1);
            public double BackoffMultiplier { get; set; } = 2.0;
            public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(30);
        }

        public RetryManager(
         ILogger<RetryManager> logger,
         RetryPolicy policy)
        {
            _logger = logger;
            _policy = policy;
        }

        public async Task<T> ExecuteWithRetry<T>(Func<Task<T>> operation)
        {
            int attempt = 0;
            Exception lastException = null;

            while (attempt < _policy.MaxAttempts)
            {
                try
                {
                    return await operation();
                }
                catch (Exception ex) when (IsRetryable(ex))
                {
                    lastException = ex;
                    attempt++;

                    if (attempt >= _policy.MaxAttempts)
                        break;

                    var delay = CalculateDelay(attempt);
                    _logger.LogWarning($"Operation failed (Attempt {attempt}/{_policy.MaxAttempts}). Retrying in {delay.TotalSeconds} seconds. Error: {ex.Message}");
                    await Task.Delay(delay);
                }
            }

            throw new MaxRetryAttemptsException(
                $"Operation failed after {attempt} attempts", lastException);
        }

        private TimeSpan CalculateDelay(int attempt)
        {
            var delay = TimeSpan.FromMilliseconds(
                _policy.InitialDelay.TotalMilliseconds *
                Math.Pow(_policy.BackoffMultiplier, attempt - 1));

            return delay > _policy.MaxDelay ? _policy.MaxDelay : delay;
        }

        private bool IsRetryable(Exception ex)
        {
            // Implement retry logic based on exception type
            // As specified in the technical document
            return ex switch
            {
                DeviceTimeoutException => true,
                DeviceBusyException => true,
                NetworkException => true,
                DatabaseConcurrencyException => true,
                _ => false
            };
        }
    }

    public class MaxRetryAttemptsException : Exception
    {
        public MaxRetryAttemptsException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}