using System;

namespace Harp.Regulator.Services;

/// <summary>
/// Represents an error that occurs when a device app cannot be installed or started.
/// </summary>
internal class DeviceAppException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DeviceAppException"/> class with the specified
    /// error message.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    public DeviceAppException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DeviceAppException"/> class with the specified
    /// error message and the exception that is the cause of this exception.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public DeviceAppException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DeviceAppException"/> class with the specified
    /// error message and the command line that failed.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="command">The command line that failed.</param>
    public DeviceAppException(string message, string command)
        : base(message)
    {
        Command = command;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DeviceAppException"/> class with the specified
    /// error message, the command line that failed, and the exception that is the cause of this
    /// exception.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="command">The command line that failed.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public DeviceAppException(string message, string command, Exception innerException)
        : base(message, innerException)
    {
        Command = command;
    }

    /// <summary>
    /// Gets the command line that failed, or an empty string if the error did not come from running
    /// a command.
    /// </summary>
    public string Command { get; } = string.Empty;
}
