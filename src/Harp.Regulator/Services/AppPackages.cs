using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NuGet.Common;
using NuGet.Configuration;
using NuGet.Packaging;
using NuGet.Packaging.Core;
using NuGet.Packaging.Signing;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;

namespace Harp.Regulator.Services;

/// <summary>
/// Provides methods to find, download and extract device app packages in the global packages folder.
/// </summary>
internal static class AppPackages
{
    static readonly string GlobalPackagesFolder = GetGlobalPackagesFolder();

    static readonly VersionFolderPathResolver PathResolver = new(GlobalPackagesFolder);

    /// <summary>
    /// Returns the highest version of the specified package within the specified range that is
    /// extracted in the global packages folder, or <see langword="null"/> if there is none.
    /// </summary>
    public static AppPackage? FindExtracted(string packageId, VersionRange range)
    {
        var packageFolder = PathResolver.GetVersionListPath(packageId);
        if (!Directory.Exists(packageFolder))
            return null;

        var extracted = Directory.EnumerateDirectories(packageFolder)
            .Select(folder => NuGetVersion.TryParse(Path.GetFileName(folder), out var version) ? version : null)
            .OfType<NuGetVersion>()
            .Where(version => File.Exists(PathResolver.GetNupkgMetadataPath(packageId, version)));
        var best = range.FindBestMatch(extracted);
        return best is null ? null : new AppPackage(packageId, best, PathResolver.GetInstallPath(packageId, best));
    }

    /// <summary>
    /// Downloads the highest version of the specified package within the specified range from the
    /// specified sources, and extracts it in the global packages folder.
    /// </summary>
    /// <param name="packageId">The identifier of the package.</param>
    /// <param name="range">The range of versions to choose from.</param>
    /// <param name="sources">The package sources to search.</param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. The default value is
    /// <see cref="CancellationToken.None"/>.
    /// </param>
    /// <returns>The package that was extracted.</returns>
    /// <exception cref="DeviceAppException">The package could not be found or extracted.</exception>
    public static async Task<AppPackage> InstallAsync(
        string packageId,
        VersionRange range,
        IReadOnlyList<string> sources,
        CancellationToken cancellationToken = default)
    {
        var logger = NullLogger.Instance;
        using var cacheContext = new SourceCacheContext();
        try
        {
            var (_, bestResource, bestVersion) = await FindBestMatchAsync(
                packageId, range, sources, cacheContext, logger, cancellationToken);
            var identity = new PackageIdentity(packageId, bestVersion);
            using var downloader = await bestResource.GetPackageDownloaderAsync(
                    identity,
                    cacheContext,
                    logger,
                    cancellationToken)
                ?? throw new DeviceAppException($"{packageId} {bestVersion.ToNormalizedString()} could not be downloaded.");
            var extractionContext = new PackageExtractionContext(
                PackageSaveMode.Defaultv3,
                XmlDocFileSaveMode.None,
                ClientPolicyContext.GetClientPolicy(NullSettings.Instance, logger),
                logger);
            await PackageExtractor.InstallFromSourceAsync(
                identity,
                downloader,
                PathResolver,
                extractionContext,
                cancellationToken);
            return new AppPackage(packageId, bestVersion, PathResolver.GetInstallPath(packageId, bestVersion));
        }
        catch (Exception ex) when (ex is FatalProtocolException or HttpRequestException or IOException)
        {
            throw new DeviceAppException(ex.Message, ex);
        }
    }

    /// <summary>
    /// Reads the metadata of the highest version of the specified package within the specified range
    /// from the specified sources, without downloading the package.
    /// </summary>
    /// <param name="packageId">The identifier of the package.</param>
    /// <param name="range">The range of versions to choose from.</param>
    /// <param name="sources">The package sources to search.</param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. The default value is
    /// <see cref="CancellationToken.None"/>.
    /// </param>
    /// <returns>The metadata of the version that <see cref="InstallAsync"/> would install.</returns>
    /// <exception cref="DeviceAppException">The package or its metadata could not be found.</exception>
    public static async Task<AppPackageMetadata> GetMetadataAsync(
        string packageId,
        VersionRange range,
        IReadOnlyList<string> sources,
        CancellationToken cancellationToken = default)
    {
        var logger = NullLogger.Instance;
        using var cacheContext = new SourceCacheContext();
        try
        {
            var (repository, _, bestVersion) = await FindBestMatchAsync(
                packageId, range, sources, cacheContext, logger, cancellationToken);
            var resource = await repository.GetResourceAsync<PackageMetadataResource>(cancellationToken);
            var metadata = resource is null
                ? null
                : await resource.GetMetadataAsync(
                    new PackageIdentity(packageId, bestVersion),
                    cacheContext,
                    logger,
                    cancellationToken);
            if (metadata is null)
            {
                throw new DeviceAppException(
                    $"The details of {packageId} {bestVersion.ToNormalizedString()} could not be read.");
            }

            var license = metadata.LicenseMetadata;
            var licenseUrl = metadata.LicenseUrl == LicenseMetadata.LicenseFileDeprecationUrl ? null : metadata.LicenseUrl;
            return new AppPackageMetadata(
                bestVersion.ToNormalizedString(),
                metadata.Authors,
                license?.License,
                license?.Type switch
                {
                    LicenseType.File => "file",
                    LicenseType.Expression => "expression",
                    _ => null
                },
                licenseUrl?.AbsoluteUri,
                metadata.ProjectUrl?.AbsoluteUri);
        }
        catch (Exception ex) when (ex is FatalProtocolException or HttpRequestException or IOException)
        {
            throw new DeviceAppException(ex.Message, ex);
        }
    }

    /// <summary>
    /// Finds the highest version of the specified package within the specified range in the
    /// specified sources, without downloading the package.
    /// </summary>
    /// <param name="packageId">The identifier of the package.</param>
    /// <param name="range">The range of versions to choose from.</param>
    /// <param name="sources">The package sources to search.</param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. The default value is
    /// <see cref="CancellationToken.None"/>.
    /// </param>
    /// <returns>The version that <see cref="InstallAsync"/> would install.</returns>
    /// <exception cref="DeviceAppException">No version within the range was found.</exception>
    public static async Task<NuGetVersion> FindBestVersionAsync(
        string packageId,
        VersionRange range,
        IReadOnlyList<string> sources,
        CancellationToken cancellationToken = default)
    {
        using var cacheContext = new SourceCacheContext();
        try
        {
            var best = await FindBestMatchAsync(
                packageId, range, sources, cacheContext, NullLogger.Instance, cancellationToken);
            return best.Version;
        }
        catch (Exception ex) when (ex is FatalProtocolException or HttpRequestException or IOException)
        {
            throw new DeviceAppException(ex.Message, ex);
        }
    }

    static async Task<BestMatch> FindBestMatchAsync(
        string packageId,
        VersionRange range,
        IReadOnlyList<string> sources,
        SourceCacheContext cacheContext,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        BestMatch? best = null;
        foreach (var source in sources)
        {
            var repository = Repository.Factory.GetCoreV3(source);
            var resource = await repository.GetResourceAsync<FindPackageByIdResource>(cancellationToken);
            if (resource is null)
                continue;

            var versions = await resource.GetAllVersionsAsync(packageId, cacheContext, logger, cancellationToken);
            var match = range.FindBestMatch(versions);
            if (match is not null && (best is null || match > best.Version))
                best = new BestMatch(repository, resource, match);
        }

        return best ?? throw new AppVersionNotFoundException(
            $"No version of {packageId} within {range.PrettyPrint()} was found in {string.Join(", ", sources)}.");
    }

    record BestMatch(SourceRepository Repository, FindPackageByIdResource Resource, NuGetVersion Version);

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
}
