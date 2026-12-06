using NuGet.Versioning;

namespace Harp.Regulator.Services;

/// <summary>
/// Represents the device app package that a firmware update takes its image from.
/// </summary>
/// <param name="PackageId">The identifier of the package.</param>
/// <param name="Version">The version of the package.</param>
/// <param name="IsDownloaded">Whether the package is already extracted in the global packages folder.</param>
internal sealed record FirmwarePackage(string PackageId, NuGetVersion Version, bool IsDownloaded);
