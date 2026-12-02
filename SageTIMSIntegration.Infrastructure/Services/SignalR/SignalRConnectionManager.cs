using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http;
using Polly;
using System.Linq;

namespace SageTIMSIntegration.Infrastructure.Services.SignalR
{
   

    public class SignalRConnectionManager : ISignalRConnectionManager, IDisposable
    {
        private readonly ILogger<SignalRConnectionManager> _logger;
        private readonly string _hubUrl;
        private readonly int _retryIntervalSeconds;
        private readonly int _maxRetryAttempts;
        private HubConnection _connection;
        private readonly SemaphoreSlim _connectionLock = new SemaphoreSlim(1, 1);
        private readonly AsyncPolicy _retryPolicy;
        private CancellationTokenSource _reconnectCts;
        private Task _reconnectTask;
        private bool _disposed;

        public bool IsConnected => _connection?.State == HubConnectionState.Connected;
        public HubConnection Connection => _connection;

        public SignalRConnectionManager(
            ILogger<SignalRConnectionManager> logger,
            string hubUrl,
            int retryIntervalSeconds = 5,
            int maxRetryAttempts = 10)
        {
            _logger = logger;
            _hubUrl = hubUrl;
            _retryIntervalSeconds = retryIntervalSeconds;
            _maxRetryAttempts = maxRetryAttempts;
            _reconnectCts = new CancellationTokenSource();

            _retryPolicy = Policy.Handle<Exception>()
                .WaitAndRetryAsync(
                    maxRetryAttempts,
                    retryAttempt => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt)),
                    (exception, timeSpan, retryCount, context) =>
                    {
                        _logger.LogWarning(exception,
                            "Error connecting to SignalR hub. Retrying in {RetryInterval}s (Attempt {RetryCount}/{MaxRetries})",
                            timeSpan.TotalSeconds, retryCount, maxRetryAttempts);
                    });
        }

        public HubConnection GetConnection()
        {
            if (_connection == null || _connection.State != HubConnectionState.Connected)
            {
                EnsureConnected().Wait();
            }

            return _connection;
        }

        public async Task EnsureConnected()
        {
            if (_connection == null || _connection.State != HubConnectionState.Connected)
            {
                await StartConnection();
            }
        }

        public async Task StartConnection()
        {
            await _connectionLock.WaitAsync();
            try
            {
                if (_connection != null && IsConnected)
                {
                    _logger.LogDebug("SignalR connection already active");
                    return;
                }

                _logger.LogInformation("Starting SignalR connection to {HubUrl}", _hubUrl);

                if (_connection == null)
                {
                    _connection = new HubConnectionBuilder()
                        .WithUrl(_hubUrl, options =>
                        {
                            options.HttpMessageHandlerFactory = (handler) =>
                            {
                                if (handler is HttpClientHandler clientHandler)
                                {
                                    // Bypass SSL validation in development
                                    if (_hubUrl.Contains("localhost") || _hubUrl.Contains("127.0.0.1"))
                                    {
                                        clientHandler.ServerCertificateCustomValidationCallback =
                                            HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
                                    }
                                }
                                return handler;
                            };
                        })
                        .WithAutomaticReconnect(new[] {
                            TimeSpan.FromSeconds(0),
                            TimeSpan.FromSeconds(2),
                            TimeSpan.FromSeconds(5),
                            TimeSpan.FromSeconds(10),
                            TimeSpan.FromSeconds(30)
                        })
                        .Build();

                    RegisterEventHandlers();
                }

                // Use retry policy for the initial connection
                await _retryPolicy.ExecuteAsync(async () =>
                {
                    await _connection.StartAsync();
                    _logger.LogInformation("Successfully connected to SignalR hub at {HubUrl}", _hubUrl);
                });

                // Reset reconnect cancellation token
                _reconnectCts?.Cancel();
                _reconnectCts = new CancellationTokenSource();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to connect to SignalR hub after {MaxRetries} retries", _maxRetryAttempts);
                throw;
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        public async Task StopConnection()
        {
            await _connectionLock.WaitAsync();
            try
            {
                if (_connection == null || !IsConnected)
                {
                    _logger.LogDebug("No active SignalR connection to stop");
                    return;
                }

                _logger.LogInformation("Stopping SignalR connection");
                _reconnectCts.Cancel();

                await _connection.StopAsync();
                await _connection.DisposeAsync();
                _connection = null;

                _logger.LogInformation("SignalR connection stopped");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error stopping SignalR connection");
                throw;
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        private void RegisterEventHandlers()
        {
            _connection.Closed += async (error) =>
            {
                _logger.LogWarning(error, "SignalR connection closed");
                await HandleReconnect();
            };

            _connection.Reconnecting += (error) =>
            {
                _logger.LogWarning(error, "SignalR connection reconnecting");
                return Task.CompletedTask;
            };

            _connection.Reconnected += (connectionId) =>
            {
                _logger.LogInformation("SignalR connection reconnected with ID: {ConnectionId}", connectionId);
                return Task.CompletedTask;
            };
        }

        private async Task HandleReconnect()
        {
            try
            {
                if (_disposed) return;

                // Start a background task to handle reconnection
                _reconnectTask = Task.Run(async () =>
                {
                    // Wait initial delay before first retry
                    await Task.Delay(TimeSpan.FromSeconds(_retryIntervalSeconds), _reconnectCts.Token);

                    int retryCount = 0;
                    while (!_reconnectCts.Token.IsCancellationRequested && retryCount < _maxRetryAttempts)
                    {
                        try
                        {
                            retryCount++;
                            _logger.LogInformation("Attempting to reconnect to SignalR hub (Attempt {RetryCount}/{MaxRetries})",
                                retryCount, _maxRetryAttempts);

                            await _connection.StartAsync(_reconnectCts.Token);
                            _logger.LogInformation("Successfully reconnected to SignalR hub");
                            return;
                        }
                        catch (Exception ex) when (!_reconnectCts.Token.IsCancellationRequested)
                        {
                            _logger.LogWarning(ex, "Failed to reconnect to SignalR hub. Retrying in {RetryInterval}s",
                                _retryIntervalSeconds * Math.Pow(2, Math.Min(retryCount, 6)));

                            // Exponential backoff with a cap
                            await Task.Delay(
                                TimeSpan.FromSeconds(_retryIntervalSeconds * Math.Pow(2, Math.Min(retryCount, 6))),
                                _reconnectCts.Token);
                        }
                    }

                    _logger.LogError("Failed to reconnect to SignalR hub after {MaxRetries} attempts", _maxRetryAttempts);
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in reconnect handler");
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;

            if (disposing)
            {
                try
                {
                    _reconnectCts?.Cancel();
                    _reconnectCts?.Dispose();

                    if (_connection != null)
                    {
                        _connection.StopAsync().Wait();
                        _connection.DisposeAsync().AsTask().Wait();
                    }

                    _connectionLock.Dispose();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error during SignalR connection manager disposal");
                }
            }

            _disposed = true;
        }

        ~SignalRConnectionManager()
        {
            Dispose(false);
        }
    }
}