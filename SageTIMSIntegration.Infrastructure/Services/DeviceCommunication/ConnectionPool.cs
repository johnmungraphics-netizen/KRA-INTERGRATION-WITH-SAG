using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Infrastructure.Services.TremolDevice;

namespace SageTIMSIntegration.Infrastructure.Services.DeviceCommunication
{
    public class ConnectionPool
    {
        private readonly ILogger<ConnectionPool> _logger;
        private readonly ILoggerFactory _loggerFactory;
        private readonly ConcurrentDictionary<string, DeviceConnectionInfo> _connections;
        private readonly SemaphoreSlim _poolLock;
        private readonly int _maxConnections;
        private readonly TimeSpan _connectionTimeout;
        private readonly TimeSpan _maxIdleTime;

        public class DeviceConnectionInfo
        {
            public TremolConnection Connection { get; set; }
            public DateTime LastUsed { get; set; }
            public int ActiveRequests { get; set; }
            public SemaphoreSlim Lock { get; } = new SemaphoreSlim(1, 1);
            public bool IsConnecting { get; set; }
        }

        public ConnectionPool(
            ILogger<ConnectionPool> logger,
            ILoggerFactory loggerFactory,
            int maxConnections = 4,
            int connectionTimeoutSeconds = 30,
            int maxIdleMinutes = 5)
        {
            _logger = logger;
            _loggerFactory = loggerFactory;
            _maxConnections = maxConnections;
            _connectionTimeout = TimeSpan.FromSeconds(connectionTimeoutSeconds);
            _maxIdleTime = TimeSpan.FromMinutes(maxIdleMinutes);
            _connections = new ConcurrentDictionary<string, DeviceConnectionInfo>();
            _poolLock = new SemaphoreSlim(_maxConnections, _maxConnections);
        }

        public async Task<TremolConnection> GetConnection(DeviceConfiguration config)
        {
            if (config == null)
                throw new ArgumentNullException(nameof(config));

            // Wait for available connection slot
            if (!await _poolLock.WaitAsync(_connectionTimeout))
            {
                throw new ConnectionPoolException("Connection pool timeout - no available connections");
            }

            try
            {
                var connectionInfo = _connections.GetOrAdd(
                    config.SerialNumber,
                    _ => new DeviceConnectionInfo()
                );

                // Try to acquire the lock for this device connection
                if (!await connectionInfo.Lock.WaitAsync(_connectionTimeout))
                {
                    _poolLock.Release();
                    throw new ConnectionPoolException($"Timeout waiting for device {config.SerialNumber} to become available");
                }

                try
                {
                    // Create new connection if needed
                    if (connectionInfo.Connection == null ||
                        !await IsConnectionValid(connectionInfo.Connection))
                    {
                        if (connectionInfo.Connection != null)
                        {
                            await CleanupConnection(config.SerialNumber);
                        }

                        // Get ZFPLabServerAddress from parameters or use default
                        string zfpAddress = "http://localhost:4444/";
                        if (config.Parameters != null && config.Parameters.TryGetValue("ZFPLabServerAddress", out var address))
                        {
                            zfpAddress = address;
                        }

                        connectionInfo.Connection = new TremolConnection(
                            _loggerFactory.CreateLogger<TremolConnection>(),
                            config,
                            zfpAddress);

                        connectionInfo.IsConnecting = true;
                        try
                        {
                            await connectionInfo.Connection.Connect();
                        }
                        finally
                        {
                            connectionInfo.IsConnecting = false;
                        }
                    }

                    connectionInfo.LastUsed = DateTime.UtcNow;
                    connectionInfo.ActiveRequests++;

                    return connectionInfo.Connection;
                }
                catch (Exception)
                {
                    // Release this connection's lock on error
                    connectionInfo.Lock.Release();
                    throw;
                }
            }
            catch (Exception ex)
            {
                // Release the pool lock on error
                _poolLock.Release();
                _logger.LogError(ex, "Error getting connection for device {DeviceId}",
                    config.SerialNumber);
                throw;
            }
        }

        public async Task ReleaseConnection(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId) || !_connections.TryGetValue(deviceId, out var connectionInfo))
            {
                _poolLock.Release();
                return;
            }

            try
            {
                connectionInfo.ActiveRequests--;
                connectionInfo.LastUsed = DateTime.UtcNow;

                if (connectionInfo.ActiveRequests == 0)
                {
                    // Start cleanup timer if no active requests
                    StartCleanupTimer(deviceId);
                }
            }
            finally
            {
                connectionInfo.Lock.Release();
                _poolLock.Release();
            }
        }

        private void StartCleanupTimer(string deviceId)
        {
            Task.Run(async () =>
            {
                await Task.Delay(_maxIdleTime);
                await CleanupIdleConnection(deviceId);
            });
        }

        private async Task CleanupIdleConnection(string deviceId)
        {
            if (!_connections.TryGetValue(deviceId, out var connectionInfo))
                return;

            // Try to acquire the lock to check if it's still idle
            if (await connectionInfo.Lock.WaitAsync(0))
            {
                try
                {
                    // Don't cleanup if the connection is being used or is in connecting state
                    if (connectionInfo.ActiveRequests > 0 || connectionInfo.IsConnecting)
                        return;

                    // Check if it's been idle long enough to clean up
                    if (DateTime.UtcNow - connectionInfo.LastUsed > _maxIdleTime)
                    {
                        await CleanupConnection(deviceId);
                    }
                }
                finally
                {
                    connectionInfo.Lock.Release();
                }
            }
        }

        private async Task CleanupConnection(string deviceId)
        {
            if (_connections.TryRemove(deviceId, out var connectionInfo))
            {
                try
                {
                    if (connectionInfo.Connection != null)
                    {
                        connectionInfo.Connection.Dispose();
                        _logger.LogInformation("Cleaned up idle connection for device {DeviceId}",
                            deviceId);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error cleaning up connection for device {DeviceId}",
                        deviceId);
                }
            }
        }

        private async Task<bool> IsConnectionValid(TremolConnection connection)
        {
            try
            {
                var status = await connection.GetStatus();
                return status.IsOnline;
            }
            catch
            {
                return false;
            }
        }
    }

    public class ConnectionPoolException : Exception
    {
        public ConnectionPoolException(string message) : base(message) { }
    }
}