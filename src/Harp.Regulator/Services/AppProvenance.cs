using System.Collections.Generic;

namespace Harp.Regulator.Services;

/// <summary>
/// Represents what is known about the device app that matches a device.
/// </summary>
internal sealed record AppProvenance(
    string PackageId,
    string Version,
    IReadOnlyList<string> Sources,
    string? Authors,
    string? License,
    string? LicenseType,
    string? LicenseUrl,
    string? ProjectUrl);
