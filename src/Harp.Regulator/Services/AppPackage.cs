using NuGet.Versioning;

namespace Harp.Regulator.Services;

/// <summary>
/// Represents a device app package extracted in the global packages folder.
/// </summary>
/// <param name="Id">The identifier of the package.</param>
/// <param name="Version">The version of the package.</param>
/// <param name="Path">The folder the package is extracted to.</param>
internal sealed record AppPackage(string Id, NuGetVersion Version, string Path);
