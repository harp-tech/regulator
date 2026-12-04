namespace Harp.Regulator.Services;

/// <summary>
/// Represents the metadata declared by one version of a device app package.
/// </summary>
public sealed record AppPackageMetadata(
    string Version,
    string? Authors,
    string? License,
    string? LicenseType,
    string? LicenseUrl,
    string? ProjectUrl);
