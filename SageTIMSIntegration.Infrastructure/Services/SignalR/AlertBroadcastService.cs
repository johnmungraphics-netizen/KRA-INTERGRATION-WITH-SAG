// Infrastructure/Services/SignalR/AlertBroadcastService.cs
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Alerts;
using SageTIMSIntegration.Infrastructure.Services.SignalR;

// Infrastructure/Services/SignalR/AlertBroadcastService.cs
public class AlertBroadcastService : IAlertBroadcastService
{
    private readonly ISignalRConnectionManager _connectionManager;
    private readonly ILogger<AlertBroadcastService> _logger;

    public AlertBroadcastService(
        ISignalRConnectionManager connectionManager,
        ILogger<AlertBroadcastService> logger)
    {
        _connectionManager = connectionManager;
        _logger = logger;
    }

    public async Task BroadcastAlert(AlertMessage alert, string[] targetGroups)
    {
        try
        {
            await _connectionManager.EnsureConnected();
            var connection = _connectionManager.GetConnection();

            await connection.InvokeAsync("NotifyAlert", alert);

            _logger.LogInformation(
                "Alert {AlertId} broadcast to groups: {Groups}",
                alert.AlertId,
                string.Join(", ", targetGroups));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Failed to broadcast alert {AlertId}",
                alert.AlertId);
            throw;
        }
    }

    public async Task BroadcastNotification(AlertNotification notification, string[] targetGroups)
    {
        try
        {
            await _connectionManager.EnsureConnected();
            var connection = _connectionManager.GetConnection();

            await connection.InvokeAsync("NotifyAlert", notification);

            _logger.LogInformation(
                "Notification {AlertId} broadcast to groups: {Groups}",
                notification.AlertId,
                string.Join(", ", targetGroups));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Failed to broadcast notification {AlertId}",
                notification.AlertId);
            throw;
        }
    }
}