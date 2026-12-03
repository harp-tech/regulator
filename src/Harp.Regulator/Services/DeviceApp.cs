namespace Harp.Regulator.Services;

/// <summary>
/// Represents the app registered for a device, including apps this launcher cannot start.
/// </summary>
public sealed record DeviceApp(string? Type, string? Package);
