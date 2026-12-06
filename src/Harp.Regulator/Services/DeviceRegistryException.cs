using System;

namespace Harp.Regulator.Services;

/// <summary>
/// Represents an error that occurs when no device registry can be read.
/// </summary>
internal class DeviceRegistryException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DeviceRegistryException"/> class with the
    /// specified error message and the exception that is the cause of this exception.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public DeviceRegistryException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
