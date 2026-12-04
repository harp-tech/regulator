using System;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;
using Harp.Regulator.Services;
using Harp.Toolkit;
using ReactiveUI.Binding.Reactive;
using ReactiveUI.Reactive;
using ReactiveUI.SourceGenerators;

namespace Harp.Regulator.ViewModels;

public partial class ComPortViewModel : ReactiveObject
{
    private const string DownloadingStatus = "Downloading...";

    private const string ReadingAppDetailsStatus = "Reading the app details...";

    private readonly DeviceAppLauncher appLauncher;

    private string status = string.Empty;

    private CancellationTokenSource? appDetailsRequest;

    public ComPortViewModel(string portName, DeviceAppLauncher launcher)
    {
        PortName = portName;
        appLauncher = launcher;

        Download = ReactiveCommand.CreateFromTask(
            DownloadAsync,
            this.WhenAnyValue(
                port => port.CanDownload,
                port => port.IsConsentGiven,
                (canDownload, consentGiven) => canDownload && consentGiven));

        Launch = ReactiveCommand.Create(
            LaunchApp,
            this.WhenAnyValue(port => port.CanLaunch));
    }

    [Reactive] public partial string PortName { get; set; }

    public string Status
    {
        get => status;
        set
        {
            this.RaiseAndSetIfChanged(ref status, value);
            StatusDetail = value;
        }
    }

    [Reactive] public partial string StatusDetail { get; private set; } = string.Empty;

    [Reactive] public partial DeviceIdentity? Info { get; set; }

    [Reactive] public partial bool IsDownloaded { get; set; }

    [Reactive] public partial bool IsRunning { get; set; }

    [Reactive] public partial bool CanDownload { get; set; }

    [Reactive] public partial bool CanLaunch { get; set; }

    [Reactive] public partial AppProvenance? AppDetails { get; private set; }

    [Reactive] public partial string AppDetailsStatus { get; private set; } = string.Empty;

    [Reactive] public partial string PackageText { get; private set; } = string.Empty;

    [Reactive] public partial string AppText { get; private set; } = string.Empty;

    [Reactive] public partial string LicenseText { get; private set; } = string.Empty;

    [Reactive] public partial Uri? LicenseUrl { get; private set; }

    [Reactive] public partial Uri? ProjectUrl { get; private set; }

    [Reactive] public partial string SourcesText { get; private set; } = string.Empty;

    [Reactive] public partial bool IsConsentGiven { get; set; }

    public ReactiveCommand<Unit, Unit> Download { get; }

    public ReactiveCommand<Unit, Unit> Launch { get; }

    public void RefreshAppState()
    {
        var info = Info;
        var appAvailable = info is not null
            && appLauncher.GetAvailability(info) == AppAvailability.Available;
        IsDownloaded = info is not null && appLauncher.IsInstalled(info);
        IsRunning = appLauncher.IsRunning(PortName);
        CanDownload = appLauncher.HasDotnetRuntime && appAvailable && !IsDownloaded;
        CanLaunch = appLauncher.HasDotnetRuntime && IsDownloaded && !IsRunning;
        _ = RefreshAppDetailsAsync(info);
    }

    private async Task RefreshAppDetailsAsync(DeviceIdentity? info)
    {
        appDetailsRequest?.Cancel();
        appDetailsRequest = null;
        if (info is null || appLauncher.GetAvailability(info) != AppAvailability.Available)
        {
            ShowAppDetails(null);
            AppDetailsStatus = info is null ? string.Empty : DescribeAvailability(info);
            return;
        }

        var request = new CancellationTokenSource();
        appDetailsRequest = request;
        if (AppDetails is null)
            AppDetailsStatus = ReadingAppDetailsStatus;

        try
        {
            var details = await appLauncher.GetProvenanceAsync(info, request.Token);
            if (request.IsCancellationRequested)
                return;

            ShowAppDetails(details);
            AppDetailsStatus = string.Empty;
        }
        catch (OperationCanceledException)
        {
        }
        catch (DeviceAppException ex) when (!request.IsCancellationRequested)
        {
            ShowAppDetails(null);
            AppDetailsStatus = $"The app details could not be read. {ex.Message}";
        }
    }

    private void ShowAppDetails(AppProvenance? details)
    {
        if (details?.PackageId != AppDetails?.PackageId || details?.Version != AppDetails?.Version)
            IsConsentGiven = false;

        AppDetails = details;
        PackageText = details is null ? string.Empty : $"{details.PackageId} {details.Version}";
        AppText = details?.Authors is null ? "App" : $"App by {details.Authors}";
        LicenseText = details switch
        {
            null => string.Empty,
            { LicenseType: "file", LicenseUrl: null } => "License included in the package",
            { License: { } license } when details.LicenseType != "file" => $"License: {license}",
            { LicenseUrl: not null } => "View license",
            _ => string.Empty
        };
        LicenseUrl = ParseUri(details?.LicenseUrl);
        ProjectUrl = ParseUri(details?.ProjectUrl);
        SourcesText = details is null ? string.Empty : $"From {string.Join(", ", details.Sources)}";
    }

    private static Uri? ParseUri(string? value)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : null;
    }

    private string DescribeAvailability(DeviceIdentity info)
    {
        return appLauncher.GetAvailability(info) switch
        {
            AppAvailability.NotRegistered => $"No device app is registered for WhoAmI {info.WhoAmI}.",
            AppAvailability.Unsupported =>
                $"An app of type {appLauncher.Registry.FindApp(info.WhoAmI)?.Type ?? "unknown"} "
                    + $"is registered for WhoAmI {info.WhoAmI}, which this launcher cannot start.",
            _ => string.Empty
        };
    }

    public override string ToString()
    {
        var detail = string.IsNullOrEmpty(StatusDetail) ? Info?.Describe() : StatusDetail;
        return string.IsNullOrEmpty(detail) ? PortName : $"{PortName}\t{detail}";
    }

    private async Task DownloadAsync()
    {
        var info = Info;
        if (info is null)
            return;

        Status = DownloadingStatus;
        try
        {
            await appLauncher.DownloadAsync(info);
            Status = string.Empty;
        }
        catch (DeviceAppException ex)
        {
            ShowFailure("Download failed.", ex);
        }

        RefreshAppState();
    }

    private void LaunchApp()
    {
        var info = Info;
        if (info is null)
            return;

        try
        {
            appLauncher.Launch(PortName, info);
        }
        catch (DeviceAppException ex)
        {
            ShowFailure("Launch failed.", ex);
        }

        RefreshAppState();
    }

    private void ShowFailure(string outcome, DeviceAppException exception)
    {
        Status = $"{outcome} {exception.Message}";
        if (!string.IsNullOrEmpty(exception.Command))
            StatusDetail = $"{Status}{Environment.NewLine}Command: {exception.Command}";
    }
}
