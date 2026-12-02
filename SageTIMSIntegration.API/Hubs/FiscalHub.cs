// API/Hubs/FiscalHub.cs
using Microsoft.AspNetCore.SignalR;
using Polly;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Alerts;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;
using System.Text.RegularExpressions;

public class FiscalHub : Hub<IFiscalClient>
{
    private readonly ILogger<FiscalHub> _logger;

    public FiscalHub(ILogger<FiscalHub> logger)
    {
        _logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        try
        {
            var user = Context.User;
            var groups = await GetUserGroups(user);

            foreach (var group in groups)
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, group);
            }

            _logger.LogInformation("Client connected: {ConnectionId}", Context.ConnectionId);
            await base.OnConnectedAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in OnConnectedAsync");
            throw;
        }
    }

    public async Task UpdateTransactionStatus(TransactionStatusUpdate statusUpdate)
    {
        try
        {
            _logger.LogInformation("Broadcasting transaction status update: DocumentId={DocumentId}, Status={Status}, Message={Message}",
           statusUpdate.DocumentId,
           statusUpdate.Status,
           statusUpdate.AdditionalData.TryGetValue("Message", out var message) ? message : "No message");

            await Clients.All.ReceiveTransactionUpdate(statusUpdate);
            _logger.LogDebug("Transaction status update sent for document {DocumentId}",
                statusUpdate.DocumentId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending transaction status update");
            throw;
        }
    }

    public async Task UpdateDeviceStatus(string deviceId, DeviceStatus status)
    {
        try
        {
            await Clients.All.ReceiveDeviceStatus(status);
            _logger.LogDebug("Device status updated for {DeviceId}", deviceId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating device status");
            throw;
        }
    }

    public async Task NotifyAlert(AlertMessage alert)
    {
        try
        {
            var targetGroups = GetTargetGroups(alert.Severity);

            foreach (var group in targetGroups)
            {
                await Clients.Group(group).ReceiveAlert(alert);
            }

            _logger.LogInformation("Alert notification sent: {AlertId}", alert.AlertId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending alert");
            throw;
        }
    }

    private async Task<string[]> GetUserGroups(System.Security.Claims.ClaimsPrincipal user)
    {
        var groups = new List<string>();

        if (user?.IsInRole("Administrator") == true)
            groups.Add("Administrators");
        if (user?.IsInRole("Operator") == true)
            groups.Add("Operators");

        return groups.ToArray();
    }

    private string[] GetTargetGroups(AlertSeverity severity) => severity switch
    {
        AlertSeverity.Critical => new[] { "Administrators", "Operators" },
        AlertSeverity.Warning => new[] { "Operators" },
        _ => new[] { "Operators" }
    };
}