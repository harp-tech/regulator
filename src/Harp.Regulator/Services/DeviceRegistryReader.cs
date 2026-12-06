using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using YamlDotNet.Core;

namespace Harp.Regulator.Services;

/// <summary>
/// Provides methods to read the device registry.
/// </summary>
internal static class DeviceRegistryReader
{
    const string PublishedRegistryLocation = "https://harp-tech.org/whoami/";
    const string RegistryLocationVariable = "HARP_REGULATOR_REGISTRY";
    const string RegistryFileName = "whoami.yml";
    const string HarpDirectoryName = ".harp";
    const string CacheDirectoryName = "cache";

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    static readonly Uri PublishedRegistryUrl = new(new Uri(PublishedRegistryLocation), RegistryFileName);

    static readonly string CachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        HarpDirectoryName,
        CacheDirectoryName,
        RegistryFileName);

    /// <summary>
    /// Reads the device registry.
    /// </summary>
    /// <remarks>
    /// The registry is read from the location specified by the <c>HARP_REGULATOR_REGISTRY</c>
    /// environment variable, or otherwise from the published registry. A successful read of the
    /// published registry is saved as the copy read by <see cref="TryReadCache"/>.
    /// </remarks>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. The default value is
    /// <see cref="CancellationToken.None"/>.
    /// </param>
    /// <returns>The registry that was read.</returns>
    /// <exception cref="DeviceRegistryException">The registry could not be read.</exception>
    public static async Task<DeviceRegistry> ReadAsync(CancellationToken cancellationToken = default)
    {
        var overrideLocation = GetOverrideLocation();
        if (overrideLocation is not null)
        {
            return TryGetRegistryUrl(overrideLocation, out var overrideUrl)
                ? Parse(await DownloadAsync(overrideUrl, overrideLocation, cancellationToken), overrideLocation)
                : ReadFile(Path.Combine(overrideLocation, RegistryFileName), overrideLocation);
        }

        var text = await DownloadAsync(PublishedRegistryUrl, PublishedRegistryLocation, cancellationToken);
        var published = Parse(text, PublishedRegistryLocation);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            await File.WriteAllTextAsync(CachePath, text, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return published;
    }

    /// <summary>
    /// Tries to read the copy of the published registry saved by the last successful read.
    /// </summary>
    /// <remarks>
    /// No copy is read when the registry location is specified by the <c>HARP_REGULATOR_REGISTRY</c>
    /// environment variable.
    /// </remarks>
    /// <param name="registry">
    /// When this method returns, contains the registry that was read, or <see langword="null"/> if no
    /// copy was read.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if the saved copy was read; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool TryReadCache([NotNullWhen(true)] out DeviceRegistry? registry)
    {
        registry = null;
        if (GetOverrideLocation() is not null)
            return false;

        try
        {
            registry = ReadFile(CachePath, CachePath);
            return true;
        }
        catch (DeviceRegistryException)
        {
            return false;
        }
    }

    static string? GetOverrideLocation()
    {
        var location = Environment.GetEnvironmentVariable(RegistryLocationVariable);
        return string.IsNullOrEmpty(location) ? null : location;
    }

    static bool TryGetRegistryUrl(string location, [NotNullWhen(true)] out Uri? registryUrl)
    {
        registryUrl = null;
        if (!Uri.TryCreate(location, UriKind.Absolute, out var site)
            || site.Scheme != Uri.UriSchemeHttps && site.Scheme != Uri.UriSchemeHttp)
            return false;

        var folder = site.AbsoluteUri.EndsWith('/') ? site : new Uri(site.AbsoluteUri + "/");
        registryUrl = new Uri(folder, RegistryFileName);
        return true;
    }

    static async Task<string> DownloadAsync(Uri registryUrl, string location, CancellationToken cancellationToken)
    {
        try
        {
            return await Http.GetStringAsync(registryUrl, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new DeviceRegistryException(
                $"The device registry could not be read from {location}. {ex.Message}", ex);
        }
    }

    static DeviceRegistry Parse(string text, string location)
    {
        try
        {
            return DeviceRegistry.Parse(text, location);
        }
        catch (YamlException ex)
        {
            throw new DeviceRegistryException(
                $"The device registry at {location} could not be read. {ex.Message}", ex);
        }
    }

    static DeviceRegistry ReadFile(string path, string location)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DeviceRegistryException($"The device registry could not be read. {ex.Message}", ex);
        }

        return Parse(text, location);
    }
}
