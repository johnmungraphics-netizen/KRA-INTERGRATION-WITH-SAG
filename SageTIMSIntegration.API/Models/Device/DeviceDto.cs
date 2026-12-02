using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace SageTIMSIntegration.API.Models.Device
{
    public class DeviceDto
    {
        public int Id { get; set; }

        [Required]
        public string IPAddress { get; set; }

        [Required]
        [Range(1, 65535)]
        public int Port { get; set; }

        [Required]
        public string Password { get; set; }

        [Required]
        public string SerialNumber { get; set; }

        public string DeviceModel { get; set; }

        public string Company { get; set; }

        public string CompanyPin { get; set; }

        public string HeadOffice { get; set; }

        public string PhysicalAddress { get; set; }

        public string PostalAddress { get; set; }

        public string ExemptionNo { get; set; }

        public bool IsActive { get; set; } = true;

        public List<LocationMappingDto> Locations { get; set; } = new List<LocationMappingDto>();

        public Dictionary<string, string> Parameters { get; set; } = new Dictionary<string, string>();
    }

    public class LocationMappingDto
    {
        public int Id { get; set; }

        public int DeviceId { get; set; }

        [Required]
        public string LocationId { get; set; }

        [Required]
        public string Name { get; set; }

        public bool IsDefault { get; set; }

        public bool IsActive { get; set; } = true;
    }

    public class DeviceStatusDto
    {
        public string SerialNumber { get; set; }

        public bool IsOnline { get; set; }

        public bool IsFiscalized { get; set; }

        public bool HasPendingTransactions { get; set; }

        public string LastInvoiceNumber { get; set; }

        public DateTime LastEODDate { get; set; }

        public int PendingTransactionCount { get; set; }

        public string DeviceIP { get; set; }

        public Dictionary<string, string> Metrics { get; set; } = new Dictionary<string, string>();
    }

    public class DeviceDiagnosticsDto
    {
        public string DeviceSerial { get; set; }

        public string LastInvoiceNumber { get; set; }

        public string LastEODDate { get; set; }

        public DeviceType DeviceType { get; set; }

        public bool IsOnline { get; set; }

        public bool IsFiscalized { get; set; }

        public bool HasPendingTransactions { get; set; }

        public int PendingCount { get; set; }

        public string Location { get; set; }
    }

    public enum DeviceType
    {
        AType,
        BType,
        CType
    }

    public class DeviceHealthDto
    {
        public string Status { get; set; }

        public DateTime Timestamp { get; set; }

        public Dictionary<string, DeviceStatusDto> DeviceStatuses { get; set; } = new Dictionary<string, DeviceStatusDto>();
    }
}