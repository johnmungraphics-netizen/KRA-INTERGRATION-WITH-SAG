using System;

namespace SageTIMSIntegration.Infrastructure.Exceptions
{
    public class DeviceTimeoutException : Exception
    {
        public DeviceTimeoutException(string message) : base(message) { }
        public DeviceTimeoutException(string message, Exception innerException)
            : base(message, innerException) { }
    }

    public class DeviceBusyException : Exception
    {
        public DeviceBusyException(string message) : base(message) { }
        public DeviceBusyException(string message, Exception innerException)
            : base(message, innerException) { }
    }

    public class NetworkException : Exception
    {
        public NetworkException(string message) : base(message) { }
        public NetworkException(string message, Exception innerException)
            : base(message, innerException) { }
    }

    public class DatabaseConcurrencyException : Exception
    {
        public DatabaseConcurrencyException(string message) : base(message) { }
        public DatabaseConcurrencyException(string message, Exception innerException)
            : base(message, innerException) { }
    }

    // Additional exceptions used in device communication
    public class DeviceAuthenticationException : Exception
    {
        public DeviceAuthenticationException(string message) : base(message) { }
        public DeviceAuthenticationException(string message, Exception innerException)
            : base(message, innerException) { }
    }

    public class DeviceConfigurationException : Exception
    {
        public DeviceConfigurationException(string message) : base(message) { }
        public DeviceConfigurationException(string message, Exception innerException)
            : base(message, innerException) { }
    }
}