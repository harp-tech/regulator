namespace Harp.Regulator.Services;

/// <summary>
/// Specifies whether a device app can be installed and started for a device.
/// </summary>
internal enum AppAvailability
{
    /// <summary>
    /// An app that this launcher can start is registered for the device.
    /// </summary>
    Available,

    /// <summary>
    /// No app is registered for the device.
    /// </summary>
    NotRegistered,

    /// <summary>
    /// The app registered for the device is of a type this launcher cannot start.
    /// </summary>
    Unsupported
}
