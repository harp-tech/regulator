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
public static class DeviceRegistryReader
{
    const string PublishedRegistryUrl = "https://harp-tech.org/whoami/whoami.yml";
    const string RegistryFileVariable = "HARP_REGULATOR_REGISTRY";
    const string RegistryFileName = "whoami.yml";
    const string HarpDirectoryName = ".harp";
    const string CacheDirectoryName = "cache";

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    static readonly string CachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        HarpDirectoryName,
        CacheDirectoryName,
        RegistryFileName);

    /// <summary>
    /// Reads the device registry.
    /// </summary>
    /// <remarks>
    /// The registry is read from the file specified by the <c>HARP_REGULATOR_REGISTRY</c> environment
    /// variable, or otherwise from the published registry. A successful read of the published registry
    /// is saved as the copy read by <see cref="TryReadCache"/>.
    /// </remarks>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. The default value is
    /// <see cref="CancellationToken.None"/>.
    /// </param>
    /// <returns>The registry that was read.</returns>
    /// <exception cref="DeviceRegistryException">The registry could not be read.</exception>
    public static async Task<DeviceRegistry> ReadAsync(CancellationToken cancellationToken = default)
    {
        var overridePath = GetOverridePath();
        if (overridePath is not null)
            return ReadFile(overridePath);

        string text;
        DeviceRegistry published;
        try
        {
            text = await Http.GetStringAsync(PublishedRegistryUrl, cancellationToken);
            published = DeviceRegistry.Parse(text, PublishedRegistryUrl);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or YamlException)
        {
            throw new DeviceRegistryException(
                $"The device registry could not be read from {PublishedRegistryUrl}. {ex.Message}", ex);
        }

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
    /// No copy is read when the registry file is specified by the <c>HARP_REGULATOR_REGISTRY</c>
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
        if (GetOverridePath() is not null)
            return false;

        try
        {
            registry = ReadFile(CachePath);
            return true;
        }
        catch (DeviceRegistryException)
        {
            return false;
        }
    }

    static string? GetOverridePath()
    {
        var path = Environment.GetEnvironmentVariable(RegistryFileVariable);
        return string.IsNullOrEmpty(path) ? null : path;
    }

    static DeviceRegistry ReadFile(string path)
    {
        try
        {
            return DeviceRegistry.Parse(File.ReadAllText(path), path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DeviceRegistryException($"The device registry could not be read. {ex.Message}", ex);
        }
        catch (YamlException ex)
        {
            throw new DeviceRegistryException($"The device registry at {path} could not be read. {ex.Message}", ex);
        }
    }
}
