using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Core.Models.Transaction;

namespace SageTIMSIntegration.Core.Interfaces
{
    public interface IDeviceManager
    {
        Task<ITremolConnection> GetDevice(string deviceId);
        Task<ITremolConnection> GetDeviceForDocument(InvoiceData document);
        Task<List<DeviceConfiguration>> GetAllDevices();
        Task InitializeDevice(DeviceConfiguration config);
        Task<DeviceDiagnostics> GetDiagnostics(string deviceId);
        Task TestConnection(string deviceId);
        Task<DeviceStatus> GetStatus(string deviceId);
        Task<ITremolConnection> GetDeviceForLocation(string location);
    }

    

    

    
}