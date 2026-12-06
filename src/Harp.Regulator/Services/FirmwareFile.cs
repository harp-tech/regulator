using Harp.Toolkit.Firmware;

namespace Harp.Regulator.Services;

/// <summary>
/// Represents a firmware image file whose name follows the Harp firmware naming convention.
/// </summary>
/// <param name="Metadata">The metadata read from the name of the image file.</param>
/// <param name="Path">The path of the image file.</param>
internal sealed record FirmwareFile(FirmwareMetadata Metadata, string Path);
