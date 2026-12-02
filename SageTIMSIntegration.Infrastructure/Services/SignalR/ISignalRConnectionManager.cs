using Microsoft.AspNetCore.SignalR.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SageTIMSIntegration.Infrastructure.Services.SignalR
{
    public interface ISignalRConnectionManager
    {
        HubConnection GetConnection();
        Task EnsureConnected();
        bool IsConnected { get; }
        HubConnection Connection { get; }
        Task StartConnection();
        Task StopConnection();



    }
}
