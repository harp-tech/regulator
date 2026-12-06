using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Bonsai.Harp;
using Harp.Toolkit;
using NuGet.Packaging;
using NuGet.Versioning;

namespace Harp.Regulator.Services;

internal class DeviceAppLauncher
{
    const string FeedVariable = "HARP_REGULATOR_FEED";
    const string ReleaseVersionVariable = "HARP_REGULATOR_RELEASE_VERSION";
    const string PublicFeedUrl = "https://api.nuget.org/v3/index.json";
    const string DotnetToolType = "dotnetTool";
    const string FirmwarePackageType = "HarpFirmware";
    const int FirmwarePackageTypeMajorVersion = 1;
    const string RuntimeFrameworkName = "Microsoft.NETCore.App";
    const string ToolSettingsFileName = "DotnetToolSettings.xml";
    const string LatestVersion = "*";

    static readonly string HostPath = FindHostPath();

    readonly Dictionary<string, Process> runningApps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Occurs when a device app started by this launcher exits, with the name of its port.
    /// </summary>
    public event Action<string>? AppExited;

    /// <summary>
    /// Gets the lowest major version of the .NET runtime that can run device apps.
    /// </summary>
    /// <remarks>
    /// This is the major version of the framework targeted by Regulator. Device apps must not target a
    /// higher framework, so a runtime of this version or later can run any of them.
    /// </remarks>
    public static int RequiredDotnetRuntimeMajorVersion { get; } = GetTargetFrameworkMajorVersion();

    /// <summary>
    /// Gets or sets the device registry used to find the app registered for a device.
    /// </summary>
    public DeviceRegistry Registry { get; set; } = DeviceRegistry.Empty;

    /// <summary>
    /// Gets a value indicating whether the last check found a .NET runtime that can run device apps.
    /// </summary>
    public bool HasDotnetRuntime { get; private set; }

    /// <summary>
    /// Checks whether a .NET runtime that can run device apps is available.
    /// </summary>
    /// <remarks>
    /// The runtime shipped beside Regulator is used when present, and otherwise the runtime found
    /// through the <c>dotnet</c> command.
    /// </remarks>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. The default value is
    /// <see cref="CancellationToken.None"/>.
    /// </param>
    public async Task CheckDotnetRuntimeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var output = await RunHostAsync(cancellationToken, "--list-runtimes");
            HasDotnetRuntime = output
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(IsRequiredDotnetRuntime);
        }
        catch (DeviceAppException)
        {
            HasDotnetRuntime = false;
        }
    }

    /// <summary>
    /// Returns a value indicating whether a device app started by this launcher is still running on
    /// the specified port.
    /// </summary>
    public bool IsRunning(string portName)
    {
        if (!runningApps.TryGetValue(portName, out var running))
            return false;

        if (!running.HasExited)
            return true;

        running.Dispose();
        runningApps.Remove(portName);
        return false;
    }

    /// <summary>
    /// Returns a value indicating whether the device app that matches the specified device is already
    /// installed.
    /// </summary>
    public bool IsInstalled(DeviceIdentity info)
    {
        var request = ResolveAppRequest(info);
        return request is not null && AppPackages.FindExtracted(request.PackageId, request.Range) is not null;
    }

    /// <summary>
    /// Gets what is known about the device app that matches the specified device, or
    /// <see langword="null"/> if no app is registered for it.
    /// </summary>
    /// <remarks>
    /// The details of an installed app are read from its package, and those of an app not yet
    /// installed from the package sources, for the version that a download would install.
    /// </remarks>
    /// <param name="info">The identity of the device.</param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. The default value is
    /// <see cref="CancellationToken.None"/>.
    /// </param>
    /// <exception cref="DeviceAppException">The details could not be read from the package sources.</exception>
    public async Task<AppProvenance?> GetProvenanceAsync(DeviceIdentity info, CancellationToken cancellationToken = default)
    {
        var request = ResolveAppRequest(info);
        if (request is null)
            return null;

        var sources = CollectPackageSources();
        var installed = AppPackages.FindExtracted(request.PackageId, request.Range);
        var metadata = installed is null
            ? await AppPackages.GetMetadataAsync(request.PackageId, request.Range, sources, cancellationToken)
            : ReadPackageMetadata(installed);
        return new AppProvenance(
            request.PackageId,
            metadata.Version,
            sources,
            metadata.Authors,
            metadata.License,
            metadata.LicenseType,
            metadata.LicenseUrl,
            metadata.ProjectUrl);
    }

    /// <summary>
    /// Installs the device app that matches the specified device without starting it.
    /// </summary>
    /// <param name="info">The identity of the device.</param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. The default value is
    /// <see cref="CancellationToken.None"/>.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// No app that this launcher can start is registered for the device.
    /// </exception>
    /// <exception cref="DeviceAppException">The app could not be installed.</exception>
    public async Task DownloadAsync(DeviceIdentity info, CancellationToken cancellationToken = default)
    {
        var request = RequireAppRequest(info);
        if (AppPackages.FindExtracted(request.PackageId, request.Range) is not null)
            return;

        await AppPackages.InstallAsync(request.PackageId, request.Range, CollectPackageSources(), cancellationToken);
    }

    /// <summary>
    /// Starts the installed device app that matches the specified device on the specified port,
    /// unless an app started by this launcher is already running on that port.
    /// </summary>
    /// <param name="portName">The name of the port the app opens.</param>
    /// <param name="info">The identity of the device.</param>
    /// <exception cref="InvalidOperationException">
    /// No app that this launcher can start is registered for the device.
    /// </exception>
    /// <exception cref="DeviceAppException">
    /// The app has not been downloaded, or could not be started.
    /// </exception>
    public void Launch(string portName, DeviceIdentity info)
    {
        if (IsRunning(portName))
            return;

        var request = RequireAppRequest(info);
        var installed = AppPackages.FindExtracted(request.PackageId, request.Range)
            ?? throw new DeviceAppException($"{request.PackageId} has not been downloaded yet.");
        var entryPoint = FindEntryPoint(installed.Path)
            ?? throw new DeviceAppException(
                $"{request.PackageId} {installed.Version.ToNormalizedString()} declares no app entry point.");

        var startInfo = CreateHostStartInfo(
            Path.GetDirectoryName(entryPoint)!,
            ["exec", entryPoint, "--port", portName]);
        var process = StartProcess(startInfo);
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => AppExited?.Invoke(portName);
        runningApps[portName] = process;
    }

    /// <summary>
    /// Finds the package that a firmware update of the specified device takes its image from, or
    /// <see langword="null"/> if the device name is not valid in a package identifier.
    /// </summary>
    /// <remarks>
    /// The package identifier is the device name between <c>Harp.</c> and <c>.Firmware</c>. This is
    /// the latest stable version of the package, or the version set by the version override. Whether
    /// the package includes an image for the device is known only once it is downloaded.
    /// </remarks>
    /// <param name="info">The identity of the device.</param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. The default value is
    /// <see cref="CancellationToken.None"/>.
    /// </param>
    /// <exception cref="DeviceAppException">No version was found in the package sources.</exception>
    public async Task<FirmwarePackage?> FindFirmwarePackageAsync(
        DeviceIdentity info,
        CancellationToken cancellationToken = default)
    {
        var packageId = FindFirmwarePackageId(info);
        if (packageId is null)
            return null;

        var versionOverride = Environment.GetEnvironmentVariable(ReleaseVersionVariable);
        var range = string.IsNullOrEmpty(versionOverride)
            ? VersionRange.Parse(LatestVersion)
            : ParseVersionOverride(versionOverride);
        var version = await AppPackages.FindBestVersionAsync(packageId, range, CollectPackageSources(), cancellationToken);
        var isDownloaded = AppPackages.FindExtracted(packageId, ExactRange(version)) is not null;
        return new FirmwarePackage(packageId, version, isDownloaded);
    }

    /// <summary>
    /// Downloads the specified package if needed and returns its firmware image for the specified
    /// device.
    /// </summary>
    /// <param name="info">The identity of the device.</param>
    /// <param name="package">The package that includes the firmware.</param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. The default value is
    /// <see cref="CancellationToken.None"/>.
    /// </param>
    /// <exception cref="DeviceAppException">
    /// The package could not be downloaded, is not a firmware package this launcher can read, or
    /// includes no firmware for the device.
    /// </exception>
    public async Task<FirmwareFile> DownloadFirmwareAsync(
        DeviceIdentity info,
        FirmwarePackage package,
        CancellationToken cancellationToken = default)
    {
        var range = ExactRange(package.Version);
        var extracted = AppPackages.FindExtracted(package.PackageId, range)
            ?? await AppPackages.InstallAsync(package.PackageId, range, CollectPackageSources(), cancellationToken);
        CheckFirmwarePackageType(extracted);
        return DeviceFirmwareUpdater.FindFirmware(extracted.Path, info)
            ?? throw new DeviceAppException(
                $"{package.PackageId} {package.Version.ToNormalizedString()} includes no firmware for "
                    + $"{info.DeviceName} with hardware version {info.HardwareVersion}.");
    }

    /// <summary>
    /// Returns a value indicating whether an app that this launcher can start is registered for the
    /// specified device.
    /// </summary>
    public AppAvailability GetAvailability(DeviceIdentity info)
    {
        var app = Registry.FindApp(info.WhoAmI);
        if (app is null)
            return AppAvailability.NotRegistered;

        return GetDotnetToolPackage(app) is null
            ? AppAvailability.Unsupported
            : AppAvailability.Available;
    }

    static int GetTargetFrameworkMajorVersion()
    {
        var targetFramework = typeof(DeviceAppLauncher).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()
            ?? throw new InvalidOperationException("The Regulator assembly declares no target framework.");
        return new FrameworkName(targetFramework.FrameworkName).Version.Major;
    }

    static string FindHostPath()
    {
        var shipped = Path.Combine(
            AppContext.BaseDirectory,
            "dotnet",
            OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        return File.Exists(shipped) ? shipped : "dotnet";
    }

    static bool IsRequiredDotnetRuntime(string listedRuntime)
    {
        var parts = listedRuntime.Split(' ', 3);
        if (parts.Length < 2 || parts[0] != RuntimeFrameworkName)
            return false;

        var version = parts[1].Split('-', 2)[0];
        return Version.TryParse(version, out var parsed) && parsed.Major >= RequiredDotnetRuntimeMajorVersion;
    }

    AppRequest RequireAppRequest(DeviceIdentity info)
    {
        return ResolveAppRequest(info)
            ?? throw new InvalidOperationException(
                $"No app that this launcher can start is registered for WhoAmI {info.WhoAmI}.");
    }

    static string? GetDotnetToolPackage(DeviceApp app)
    {
        return app.Type == DotnetToolType && !string.IsNullOrEmpty(app.Package)
            ? app.Package
            : null;
    }

    string? FindPackageId(DeviceIdentity info)
    {
        var app = Registry.FindApp(info.WhoAmI);
        return app is null ? null : GetDotnetToolPackage(app);
    }

    static string? FindFirmwarePackageId(DeviceIdentity info)
    {
        var packageId = $"Harp.{info.DeviceName}.Firmware";
        return PackageIdValidator.IsValidPackageId(packageId) ? packageId : null;
    }

    static void CheckFirmwarePackageType(AppPackage package)
    {
        using var reader = new PackageFolderReader(package.Path);
        var packageType = reader.NuspecReader.GetPackageTypes().FirstOrDefault(
            type => string.Equals(type.Name, FirmwarePackageType, StringComparison.OrdinalIgnoreCase));
        var packageName = $"{package.Id} {package.Version.ToNormalizedString()}";
        if (packageType is null)
            throw new DeviceAppException($"{packageName} is not a Harp firmware package.");

        if (packageType.Version.Major != FirmwarePackageTypeMajorVersion)
        {
            throw new DeviceAppException(
                $"{packageName} is a version {packageType.Version} firmware package, which this release of "
                    + "Regulator cannot read.");
        }
    }

    AppRequest? ResolveAppRequest(DeviceIdentity info)
    {
        var packageId = FindPackageId(info);
        if (packageId is null)
            return null;

        var versionOverride = Environment.GetEnvironmentVariable(ReleaseVersionVariable);
        if (!string.IsNullOrEmpty(versionOverride))
            return new AppRequest(packageId, versionOverride, ParseVersionOverride(versionOverride));

        var version = info.FirmwareVersion.ToString();
        return new AppRequest(packageId, version, LatestPatchRange(info.FirmwareVersion));
    }

    static VersionRange LatestPatchRange(HarpVersion firmwareVersion)
    {
        var major = firmwareVersion.Major.GetValueOrDefault();
        var minor = firmwareVersion.Minor.GetValueOrDefault();
        var minVersion = new NuGetVersion(major, minor, 0);
        var maxVersion = new NuGetVersion(major, minor + 1, 0);
        return new VersionRange(
            minVersion,
            includeMinVersion: true,
            maxVersion,
            includeMaxVersion: false,
            new FloatRange(NuGetVersionFloatBehavior.Patch, minVersion));
    }

    static VersionRange ParseVersionOverride(string versionOverride)
    {
        return NuGetVersion.TryParse(versionOverride, out var exact)
            ? ExactRange(exact)
            : VersionRange.Parse(versionOverride);
    }

    static VersionRange ExactRange(NuGetVersion version)
    {
        return new VersionRange(version, includeMinVersion: true, version, includeMaxVersion: true);
    }

    static string? FindEntryPoint(string packagePath)
    {
        var toolsPath = Path.Combine(packagePath, "tools");
        if (!Directory.Exists(toolsPath))
            return null;

        var settingsPath = Directory
            .EnumerateFiles(toolsPath, ToolSettingsFileName, SearchOption.AllDirectories)
            .FirstOrDefault();
        if (settingsPath is null)
            return null;

        try
        {
            var entryPoint = XDocument.Load(settingsPath)
                .Descendants()
                .FirstOrDefault(element => element.Name.LocalName == "Command")
                ?.Attribute("EntryPoint")
                ?.Value;
            return string.IsNullOrEmpty(entryPoint)
                ? null
                : Path.Combine(Path.GetDirectoryName(settingsPath)!, entryPoint);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    static AppPackageMetadata ReadPackageMetadata(AppPackage package)
    {
        var version = package.Version.ToNormalizedString();
        var unknown = new AppPackageMetadata(version, null, null, null, null, null);
        var nuspecPath = Directory.Exists(package.Path)
            ? Directory.EnumerateFiles(package.Path, "*.nuspec").FirstOrDefault()
            : null;
        if (nuspecPath is null)
            return unknown;

        try
        {
            var document = XDocument.Load(nuspecPath);
            XElement? Element(string name) => document.Descendants()
                .FirstOrDefault(element => element.Name.LocalName == name);

            var license = Element("license");
            return new AppPackageMetadata(
                version,
                Element("authors")?.Value,
                license?.Value ?? Element("licenseUrl")?.Value,
                license?.Attribute("type")?.Value,
                null,
                Element("projectUrl")?.Value);
        }
        catch (System.Xml.XmlException)
        {
            return unknown;
        }
    }

    static string[] CollectPackageSources()
    {
        var feed = Environment.GetEnvironmentVariable(FeedVariable);
        return [string.IsNullOrEmpty(feed) ? PublicFeedUrl : feed];
    }

    static async Task<string> RunHostAsync(CancellationToken cancellationToken, params string[] arguments)
    {
        var startInfo = CreateHostStartInfo(AppContext.BaseDirectory, arguments);
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;

        using var process = StartProcess(startInfo);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var error = await errorTask;
        var output = await outputTask;
        if (process.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(error) ? output : error;
            throw new DeviceAppException(
                string.IsNullOrWhiteSpace(detail) ? $"The command exited with code {process.ExitCode}." : detail.Trim(),
                FormatCommandLine(startInfo));
        }

        return output;
    }

    static Process StartProcess(ProcessStartInfo startInfo)
    {
        var commandLine = FormatCommandLine(startInfo);
        try
        {
            return Process.Start(startInfo)
                ?? throw new DeviceAppException("The process could not be started.", commandLine);
        }
        catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
        {
            throw new DeviceAppException(ex.Message, commandLine, ex);
        }
    }

    static string FormatCommandLine(ProcessStartInfo startInfo)
    {
        return string.Join(' ', startInfo.ArgumentList.Prepend(startInfo.FileName));
    }

    static ProcessStartInfo CreateHostStartInfo(string workingDirectory, IEnumerable<string> arguments)
    {
        var startInfo = new ProcessStartInfo(HostPath)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    record AppRequest(string PackageId, string Version, VersionRange Range);
}
