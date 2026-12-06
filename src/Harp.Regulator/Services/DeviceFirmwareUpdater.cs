using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Harp.Toolkit;
using Harp.Toolkit.Firmware;
using Harp.Toolkit.Firmware.ATxmega;
using Harp.Toolkit.Firmware.Pico;

namespace Harp.Regulator.Services;

/// <summary>
/// Provides methods to find the firmware images included in a device app package and write them to a
/// device.
/// </summary>
internal static class DeviceFirmwareUpdater
{
    const string FirmwareFolder = "firmware";
    const string ATxmegaImageExtension = ".hex";
    const string PicoImageExtension = ".uf2";
    const int HarpTimeoutMilliseconds = 2000;
    const int ReadyTimeoutMilliseconds = 20000;

    /// <summary>
    /// Returns the firmware image in the specified extracted package that supports the specified
    /// device, or <see langword="null"/> if the package includes none.
    /// </summary>
    /// <param name="packagePath">The folder the package is extracted to.</param>
    /// <param name="identity">The identity of the device.</param>
    public static FirmwareFile? FindFirmware(string packagePath, DeviceIdentity identity)
    {
        var folder = Path.Combine(packagePath, FirmwareFolder);
        if (!Directory.Exists(folder))
            return null;

        return Directory.EnumerateFiles(folder)
            .Select(path => TryReadFirmwareFile(path, out var firmware) ? firmware : null)
            .OfType<FirmwareFile>()
            .FirstOrDefault(firmware => firmware.Metadata.Supports(identity.DeviceName, identity.HardwareVersion));
    }

    /// <summary>
    /// Reads the firmware metadata from the name of the specified image file.
    /// </summary>
    /// <param name="path">The path of the image file.</param>
    /// <param name="firmware">
    /// When this method returns, contains the firmware image if its name follows the Harp firmware
    /// naming convention; otherwise, <see langword="null"/>.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if the name follows the convention; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool TryReadFirmwareFile(string path, [NotNullWhen(true)] out FirmwareFile? firmware)
    {
        firmware = FirmwareMetadata.TryParse(Path.GetFileNameWithoutExtension(path), out var metadata)
            ? new FirmwareFile(metadata, path)
            : null;
        return firmware is not null;
    }

    /// <summary>
    /// Returns a value indicating whether Regulator can write the specified firmware image.
    /// </summary>
    public static bool CanWrite(FirmwareFile firmware)
    {
        return IsATxmegaImage(firmware) || IsPicoImage(firmware);
    }

    static bool IsATxmegaImage(FirmwareFile firmware)
    {
        return string.Equals(Path.GetExtension(firmware.Path), ATxmegaImageExtension, StringComparison.OrdinalIgnoreCase);
    }

    static bool IsPicoImage(FirmwareFile firmware)
    {
        return string.Equals(Path.GetExtension(firmware.Path), PicoImageExtension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Writes the specified firmware image to the device on the specified port.
    /// </summary>
    /// <remarks>
    /// The update accepts cancellation only before it resets the device.
    /// </remarks>
    /// <param name="portName">The name of the port the device is connected to.</param>
    /// <param name="firmware">The firmware image to write.</param>
    /// <param name="forceUpdate">
    /// <see langword="true"/> to write the image without reading the identity of the device, as for a
    /// device left in its bootloader by a previous update; otherwise, <see langword="false"/>.
    /// </param>
    /// <param name="progress">The optional object that receives update progress reports.</param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. The default value is
    /// <see cref="CancellationToken.None"/>.
    /// </param>
    /// <exception cref="NotSupportedException">The image is for a core that Regulator cannot update.</exception>
    public static async Task UpdateAsync(
        string portName,
        FirmwareFile firmware,
        bool forceUpdate,
        IProgress<UpdateProgress>? progress = default,
        CancellationToken cancellationToken = default)
    {
        if (IsATxmegaImage(firmware))
        {
            var image = ATxmegaFirmware.FromFile(firmware.Metadata, firmware.Path);
            await Bootloader.UpdateFirmwareAsync(
                portName,
                image,
                forceUpdate,
                HarpTimeoutMilliseconds,
                progress,
                cancellationToken);
        }
        else if (IsPicoImage(firmware))
        {
            var image = PicoFirmware.FromFile(firmware.Metadata, firmware.Path);
            await BootRom.UpdateFirmwareAsync(
                portName,
                image,
                forceUpdate,
                HarpTimeoutMilliseconds,
                progress,
                cancellationToken);
        }
        else
        {
            throw new NotSupportedException(
                $"Firmware images of type {Path.GetExtension(firmware.Path)} cannot be written yet.");
        }
    }

    /// <summary>
    /// Waits until the device on the specified port answers Harp commands after an update.
    /// </summary>
    /// <param name="portName">The name of the port the device is connected to.</param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. The default value is
    /// <see cref="CancellationToken.None"/>.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if the device answered in time; otherwise, <see langword="false"/>.
    /// </returns>
    public static Task<bool> WaitUntilReadyAsync(string portName, CancellationToken cancellationToken = default)
    {
        return FirmwareUpdate.WaitUntilReadyAsync(portName, ReadyTimeoutMilliseconds, cancellationToken);
    }
}
