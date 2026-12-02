namespace SageTIMSIntegration.Core.Models.ErrorHandling
{
    public enum ErrorCategory
    {
        // Device Errors
        DeviceOffline,
        DeviceTimeout,
        DeviceAuthError,
        DeviceBusy,

        // Validation Errors
        InvalidAmount,
        MissingHSCode,
        InvalidVATRate,

        // Credit Note Errors
        BaseInvoiceNotFound,
        BaseInvoiceExpired,
        DeviceMismatch,

        // System Errors
        DatabaseError,
        ConfigurationError,
        NetworkError
    }

    public class ErrorDefinition
    {
        public string Code { get; set; }
        public ErrorCategory Category { get; set; }
        public string Message { get; set; }
        public bool IsRetryable { get; set; }
        public string Resolution { get; set; }
    }

    public class ErrorResponse
    {
        public string ErrorCode { get; set; }
        public string Message { get; set; }
        public ErrorCategory Category { get; set; }
        public string Resolution { get; set; }
    }
}