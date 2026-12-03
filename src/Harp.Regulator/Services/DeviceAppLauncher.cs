using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Harp.Toolkit;

namespace Harp.Regulator.Services;

public class DeviceAppLauncher
{
    readonly Dictionary<string, Process> runningApps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Occurs when a device app started by this launcher exits, with the name of its port.
    /// </summary>
    public event Action<string>? AppExited;

    const string HarpDirectoryName = ".harp";
    const string FeedVariable = "HARP_REGULATOR_FEED";
    const string AppVersionVariable = "HARP_REGULATOR_APP_VERSION";
    const string NuGetConfigFileName = "nuget.config";
    const string PublicFeedUrl = "https://api.nuget.org/v3/index.json";
    const string DotnetToolType = "dotnetTool";

    const string EmptyManifest = """
        {
          "version": 1,
          "isRoot": true,
          "tools": {}
        }
        """;

    /// <summary>
    /// Gets the lowest major version of the .NET SDK that can install and run device apps.
    /// </summary>
    /// <remarks>
    /// This is the major version of the framework targeted by Regulator. Device apps must not target a
    /// higher framework, so an SDK of this version or later can install and run any of them.
    /// </remarks>
    public static int RequiredDotnetSdkMajorVersion { get; } = GetTargetFrameworkMajorVersion();

    static int GetTargetFrameworkMajorVersion()
    {
        var targetFramework = typeof(DeviceAppLauncher).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()
            ?? throw new InvalidOperationException("The Regulator assembly declares no target framework.");
        return new FrameworkName(targetFramework.FrameworkName).Version.Major;
    }

    /// <summary>
    /// Gets or sets the device registry used to find the app registered for a device.
    /// </summary>
    public DeviceRegistry Registry { get; set; } = DeviceRegistry.Empty;

    /// <summary>
    /// Gets a value indicating whether the last check found a .NET SDK that can install and run
    /// device apps.
    /// </summary>
    public bool HasDotnetSdk { get; private set; }

    /// <summary>
    /// Checks whether a .NET SDK that can install and run device apps is installed.
    /// </summary>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. The default value is
    /// <see cref="CancellationToken.None"/>.
    /// </param>
    public async Task CheckDotnetSdkAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var output = await RunDotnetAsync(AppContext.BaseDirectory, cancellationToken, "--list-sdks");
            HasDotnetSdk = output
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(IsRequiredDotnetSdk);
        }
        catch (DeviceAppException)
        {
            HasDotnetSdk = false;
        }
    }

    static bool IsRequiredDotnetSdk(string listedSdk)
    {
        var version = listedSdk.Split(' ', 2)[0].Split('-', 2)[0];
        return Version.TryParse(version, out var parsed) && parsed.Major >= RequiredDotnetSdkMajorVersion;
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
        var location = ResolveDotnetToolLocation(info);
        return location is not null
            && FindInstalledTool(location.ManifestPath, location.PackageId) is not null;
    }

    /// <summary>
    /// Returns a value indicating whether installing the device app that matches the specified device
    /// requires a download from a package source.
    /// </summary>
    public bool NeedsNetwork(DeviceIdentity info)
    {
        var location = ResolveDotnetToolLocation(info);
        if (location is null)
            return false;

        return IsFloating(location.RequestedVersion)
            || !Directory.Exists(GetCachedPackageDirectory(location.PackageId, location.RequestedVersion));
    }

    /// <summary>
    /// Gets what is known about the device app that matches the specified device, or
    /// <see langword="null"/> if no app is registered for it.
    /// </summary>
    public AppProvenance? GetProvenance(DeviceIdentity info)
    {
        var location = ResolveDotnetToolLocation(info);
        if (location is null)
            return null;

        var sources = CollectPackageSources().Select(source => source.Value).ToArray();
        var installed = FindInstalledTool(location.ManifestPath, location.PackageId);
        var packageVersion = installed?.Version
            ?? (IsFloating(location.RequestedVersion) ? null : location.RequestedVersion);
        var metadata = packageVersion is null
            ? PackageMetadata.Unknown
            : ReadPackageMetadata(GetCachedPackageDirectory(location.PackageId, packageVersion));
        return new AppProvenance(
            location.PackageId,
            installed?.Version ?? location.Version,
            sources,
            metadata.Authors,
            metadata.License,
            metadata.LicenseType,
            metadata.ProjectUrl,
            metadata.RequiresLicenseAcceptance);
    }

    static PackageMetadata ReadPackageMetadata(string packageDirectory)
    {
        var nuspecPath = Directory.Exists(packageDirectory)
            ? Directory.EnumerateFiles(packageDirectory, "*.nuspec").FirstOrDefault()
            : null;
        if (nuspecPath is null)
            return PackageMetadata.Unknown;

        try
        {
            var document = XDocument.Load(nuspecPath);
            XElement? Element(string name) => document.Descendants()
                .FirstOrDefault(element => element.Name.LocalName == name);

            var license = Element("license");
            return new PackageMetadata(
                Element("authors")?.Value,
                license?.Value ?? Element("licenseUrl")?.Value,
                license?.Attribute("type")?.Value,
                Element("projectUrl")?.Value,
                string.Equals(Element("requireLicenseAcceptance")?.Value, "true", StringComparison.OrdinalIgnoreCase));
        }
        catch (System.Xml.XmlException)
        {
            return PackageMetadata.Unknown;
        }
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
        var location = RequireDotnetToolLocation(info);
        if (FindInstalledTool(location.ManifestPath, location.PackageId) is not null)
            return;

        Directory.CreateDirectory(Path.GetDirectoryName(location.ManifestPath)!);
        if (!File.Exists(location.ManifestPath))
            await File.WriteAllTextAsync(location.ManifestPath, EmptyManifest, cancellationToken);

        var configPath = WriteNuGetConfig(location.ToolRoot, CollectPackageSources());
        await RunDotnetAsync(
            location.ToolRoot,
            cancellationToken,
            "tool", "install", location.PackageId,
            "--version", location.RequestedVersion,
            "--local",
            "--configfile", configPath);

        if (FindInstalledTool(location.ManifestPath, location.PackageId) is null)
            throw new DeviceAppException($"The tool manifest lists no command for {location.PackageId}.");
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

        var location = RequireDotnetToolLocation(info);
        var installed = FindInstalledTool(location.ManifestPath, location.PackageId)
            ?? throw new DeviceAppException($"{location.PackageId} has not been downloaded yet.");
        StartTool(location.ToolRoot, installed.Command, portName);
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

    DotnetToolLocation RequireDotnetToolLocation(DeviceIdentity info)
    {
        return ResolveDotnetToolLocation(info)
            ?? throw new InvalidOperationException(
                $"No app that this launcher can start is registered for WhoAmI {info.WhoAmI}.");
    }

    static string? GetDotnetToolPackage(DeviceApp app)
    {
        return app.Type == DotnetToolType && !string.IsNullOrEmpty(app.Package)
            ? app.Package
            : null;
    }

    DotnetToolLocation? ResolveDotnetToolLocation(DeviceIdentity info)
    {
        var app = Registry.FindApp(info.WhoAmI);
        var packageId = app is null ? null : GetDotnetToolPackage(app);
        if (packageId is null)
            return null;

        var versionOverride = Environment.GetEnvironmentVariable(AppVersionVariable);
        var version = versionOverride ?? info.FirmwareVersion.ToString();
        var requestedVersion = versionOverride ?? $"{version}.*";
        var toolRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            HarpDirectoryName,
            "tools",
            packageId,
            version);
        return new DotnetToolLocation(
            packageId,
            version,
            requestedVersion,
            toolRoot,
            ResolveManifestPath(toolRoot));
    }

    static bool IsFloating(string version)
    {
        return version.Contains('*');
    }

    static string GetCachedPackageDirectory(string packageId, string version)
    {
        return Path.Combine(
            GetGlobalPackagesFolder(),
            packageId.ToLowerInvariant(),
            version.ToLowerInvariant());
    }

    static string GetGlobalPackagesFolder()
    {
        var configured = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        return !string.IsNullOrEmpty(configured)
            ? configured
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".nuget",
                "packages");
    }

    record DotnetToolLocation(
        string PackageId,
        string Version,
        string RequestedVersion,
        string ToolRoot,
        string ManifestPath);

    record InstalledTool(string Version, string Command);

    record PackageMetadata(
        string? Authors,
        string? License,
        string? LicenseType,
        string? ProjectUrl,
        bool RequiresLicenseAcceptance)
    {
        public static readonly PackageMetadata Unknown = new(null, null, null, null, false);
    }

    static IEnumerable<KeyValuePair<string, string>> CollectPackageSources()
    {
        yield return new KeyValuePair<string, string>("nuget.org", PublicFeedUrl);

        var feed = Environment.GetEnvironmentVariable(FeedVariable);
        if (!string.IsNullOrEmpty(feed))
            yield return new KeyValuePair<string, string>("regulator-feed", feed);
    }

    static string WriteNuGetConfig(string toolRoot, IEnumerable<KeyValuePair<string, string>> sources)
    {
        var packageSources = new XElement("packageSources", new XElement("clear"));
        foreach (var source in sources)
        {
            packageSources.Add(new XElement(
                "add",
                new XAttribute("key", source.Key),
                new XAttribute("value", source.Value)));
        }

        var configPath = Path.Combine(toolRoot, NuGetConfigFileName);
        new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement("configuration", packageSources))
            .Save(configPath);
        return configPath;
    }

    static string ResolveManifestPath(string toolRoot)
    {
        var configManifest = Path.Combine(toolRoot, ".config", "dotnet-tools.json");
        if (File.Exists(configManifest))
            return configManifest;

        var rootManifest = Path.Combine(toolRoot, "dotnet-tools.json");
        return File.Exists(rootManifest) ? rootManifest : configManifest;
    }

    static InstalledTool? FindInstalledTool(string manifestPath, string packageId)
    {
        if (!File.Exists(manifestPath))
            return null;

        using var stream = File.OpenRead(manifestPath);
        JsonDocument manifest;
        try
        {
            manifest = JsonDocument.Parse(stream);
        }
        catch (JsonException)
        {
            return null;
        }

        using var document = manifest;
        if (!document.RootElement.TryGetProperty("tools", out var tools))
            return null;

        foreach (var tool in tools.EnumerateObject())
        {
            if (!string.Equals(tool.Name, packageId, StringComparison.OrdinalIgnoreCase))
                continue;

            if (tool.Value.TryGetProperty("version", out var version) &&
                version.ValueKind == JsonValueKind.String &&
                tool.Value.TryGetProperty("commands", out var commands) &&
                commands.ValueKind == JsonValueKind.Array &&
                commands.GetArrayLength() > 0 &&
                commands[0].ValueKind == JsonValueKind.String &&
                version.GetString() is { } installedVersion &&
                commands[0].GetString() is { } command)
            {
                return new InstalledTool(installedVersion, command);
            }
        }

        return null;
    }

    static async Task<string> RunDotnetAsync(
        string workingDirectory,
        CancellationToken cancellationToken,
        params string[] arguments)
    {
        var startInfo = CreateDotnetStartInfo(workingDirectory, arguments);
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

    void StartTool(string workingDirectory, string command, string portName)
    {
        var startInfo = CreateDotnetStartInfo(
            workingDirectory,
            ["tool", "run", command, "--", "--port", portName]);
        var process = StartProcess(startInfo);
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => AppExited?.Invoke(portName);
        runningApps[portName] = process;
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

    static ProcessStartInfo CreateDotnetStartInfo(string workingDirectory, IEnumerable<string> arguments)
    {
        var startInfo = new ProcessStartInfo("dotnet")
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
}
