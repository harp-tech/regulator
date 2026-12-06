namespace Harp.Regulator.Services;

/// <summary>
/// Represents the error that occurs when no version of a device app package within the requested
/// range is published in the package sources.
/// </summary>
internal class AppVersionNotFoundException : DeviceAppException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AppVersionNotFoundException"/> class with the
    /// specified error message.
    /// </summary>
    /// <param name="message">The message that describes the error.</param>
    public AppVersionNotFoundException(string message)
        : base(message)
    {
    }
}
