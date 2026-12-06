using System;
using System.IO;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;
using Bonsai.Harp;
using Harp.Regulator.Services;
using Harp.Toolkit;
using Harp.Toolkit.Firmware;
using Harp.Toolkit.Firmware.Pico;
using NuGet.Versioning;
using ReactiveUI.Binding.Reactive;
using ReactiveUI.Reactive;
using ReactiveUI.SourceGenerators;

namespace Harp.Regulator.ViewModels;

internal partial class ComPortViewModel : ReactiveObject
{
    private const string DownloadingStatus = "Downloading...";

    private const string ReadingAppDetailsStatus = "Reading the app details...";

    private const string WaitingForDeviceStatus = "Waiting for the device to start...";

    private const int ProbeTimeoutMilliseconds = 500;

    private const int MaxRecoveryAttempts = 2;

    private static readonly Uri ToolkitUpdateGuideUrl = new("https://harp-tech.org/toolkit/articles/update.html");

    private readonly DeviceAppLauncher appLauncher;

    private string status = string.Empty;

    private CancellationTokenSource? appDetailsRequest;

    private CancellationTokenSource? firmwareRequest;

    private CancellationTokenSource? firmwareUpdate;

    private FirmwareFile? recoveryFirmware;

    private int recoveryAttempts;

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

        WriteFirmware = ReactiveCommand.CreateFromTask(
            WriteReleaseFirmwareAsync,
            this.WhenAnyValue(port => port.CanWriteFirmware));

        WriteFirmwareFile = ReactiveCommand.CreateFromTask(
            WriteSelectedFirmwareFileAsync,
            this.WhenAnyValue(port => port.CanWriteFirmwareFile));

        ClearFirmwareFile = ReactiveCommand.Create(
            ClearSelectedFirmwareFile,
            this.WhenAnyValue(port => port.CanChooseFirmwareFile));

        this.WhenAnyValue(
                port => port.Info,
                port => port.IsRunning,
                port => port.IsUpdatingFirmware,
                port => port.IsFirmwareUpdateFinished,
                (info, running, updating, finished) => info is not null && !running && !updating && !finished)
            .Subscribe(canChoose => CanChooseFirmwareFile = canChoose);

        this.WhenAnyValue(
                port => port.CanWriteFirmware,
                port => port.FirmwareFileText,
                (canWrite, fileText) => canWrite && string.IsNullOrEmpty(fileText))
            .Subscribe(visible => IsReleaseUpdateVisible = visible);

        this.WhenAnyValue(
                port => port.CanChooseFirmwareFile,
                port => port.FirmwareFileText,
                port => port.IsFirmwareUpdateAvailable,
                (canChoose, fileText, updateAvailable) => canChoose && string.IsNullOrEmpty(fileText) && !updateAvailable)
            .Subscribe(visible => IsLoadFirmwareFileVisible = visible);

        this.WhenAnyValue(
                port => port.IsRunning,
                port => port.IsUpdatingFirmware,
                (running, updating) => !running && !updating)
            .Subscribe(canLoad => CanLoadFirmwareFile = canLoad);

        this.WhenAnyValue(port => port.Info)
            .Subscribe(_ => ClearSelectedFirmwareFile());

        this.WhenAnyValue(
                port => port.Info,
                port => port.PortName,
                (info, portName) => info?.DeviceName ?? portName)
            .Subscribe(title => Title = title);

        CancelFirmwareUpdate = ReactiveCommand.Create(
            () => firmwareUpdate?.Cancel(),
            this.WhenAnyValue(port => port.CanCancelFirmwareUpdate));

        RetryFirmware = ReactiveCommand.CreateFromTask(
            RetryFirmwareAsync,
            this.WhenAnyValue(port => port.CanRetryFirmware));

        this.WhenAnyValue(
                port => port.IsFirmwareUpdateFinished,
                port => port.IsFirmwareRecoveryPending,
                (finished, recoveryPending) => finished && !recoveryPending)
            .Subscribe(canDismiss => CanDismissFirmwareResult = canDismiss);

        DismissFirmwareResult = ReactiveCommand.Create(
            ClearFirmwareResult,
            this.WhenAnyValue(port => port.CanDismissFirmwareResult));

        this.WhenAnyValue(
                port => port.IsUpdatingFirmware,
                port => port.IsFirmwareResetDone,
                (updating, resetDone) => updating && !resetDone)
            .Subscribe(canCancel => CanCancelFirmwareUpdate = canCancel);

        this.WhenAnyValue(
                port => port.IsFirmwareUpdateAvailable,
                port => port.IsAppMissing,
                (available, appMissing) => available && appMissing)
            .Subscribe(suggested => IsFirmwareUpdateSuggested = suggested);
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

    [Reactive] public partial string Title { get; private set; } = string.Empty;

    [Reactive] public partial bool IsDownloaded { get; set; }

    [Reactive] public partial bool IsRunning { get; set; }

    [Reactive] public partial bool CanDownload { get; set; }

    [Reactive] public partial bool CanLaunch { get; set; }

    [Reactive] public partial AppProvenance? AppDetails { get; private set; }

    [Reactive] public partial string AppDetailsStatus { get; private set; } = string.Empty;

    [Reactive] public partial bool IsAppMissing { get; private set; }

    [Reactive] public partial string PackageText { get; private set; } = string.Empty;

    [Reactive] public partial string AppText { get; private set; } = string.Empty;

    [Reactive] public partial string LicenseText { get; private set; } = string.Empty;

    [Reactive] public partial Uri? LicenseUrl { get; private set; }

    [Reactive] public partial Uri? ProjectUrl { get; private set; }

    [Reactive] public partial string SourcesText { get; private set; } = string.Empty;

    [Reactive] public partial bool IsConsentGiven { get; set; }

    public ReactiveCommand<Unit, Unit> Download { get; }

    public ReactiveCommand<Unit, Unit> Launch { get; }

    [Reactive] public partial FirmwarePackage? FirmwarePackage { get; private set; }

    [Reactive] public partial bool IsFirmwareUpdateAvailable { get; private set; }

    [Reactive] public partial bool IsFirmwareUpdateSuggested { get; private set; }

    [Reactive] public partial string FirmwareText { get; private set; } = string.Empty;

    [Reactive] public partial string FirmwareConfirmationText { get; private set; } = string.Empty;

    [Reactive] public partial string FirmwareStatus { get; private set; } = string.Empty;

    [Reactive] public partial Uri? FirmwareHelpUrl { get; private set; }

    [Reactive] public partial bool CanWriteFirmware { get; private set; }

    [Reactive] public partial bool IsUpdatingFirmware { get; private set; }

    [Reactive] public partial bool IsFirmwareResetDone { get; private set; }

    [Reactive] public partial bool IsFirmwareUpdateFinished { get; private set; }

    [Reactive] public partial bool CanCancelFirmwareUpdate { get; private set; }

    [Reactive] public partial bool IsFirmwareRecoveryPending { get; private set; }

    [Reactive] public partial bool CanRetryFirmware { get; private set; }

    [Reactive] public partial bool CanDismissFirmwareResult { get; private set; }

    [Reactive] public partial double FirmwareProgress { get; private set; }

    [Reactive] public partial bool IsReleaseUpdateVisible { get; private set; }

    [Reactive] public partial FirmwareFile? SelectedFirmwareFile { get; private set; }

    [Reactive] public partial string FirmwareFileText { get; private set; } = string.Empty;

    [Reactive] public partial bool CanWriteFirmwareFile { get; private set; }

    [Reactive] public partial bool CanChooseFirmwareFile { get; private set; }

    [Reactive] public partial bool IsLoadFirmwareFileVisible { get; private set; }

    [Reactive] public partial bool CanLoadFirmwareFile { get; private set; }

    public ReactiveCommand<Unit, Unit> WriteFirmware { get; }

    public ReactiveCommand<Unit, Unit> WriteFirmwareFile { get; }

    public ReactiveCommand<Unit, Unit> ClearFirmwareFile { get; }

    public ReactiveCommand<Unit, Unit> CancelFirmwareUpdate { get; }

    public ReactiveCommand<Unit, Unit> RetryFirmware { get; }

    public ReactiveCommand<Unit, Unit> DismissFirmwareResult { get; }

    public void RefreshAppState()
    {
        var info = Info;
        var appAvailable = info is not null
            && appLauncher.GetAvailability(info) == AppAvailability.Available;
        IsDownloaded = info is not null && appLauncher.IsInstalled(info);
        IsRunning = appLauncher.IsRunning(PortName);
        CanDownload = appLauncher.HasDotnetRuntime && appAvailable && !IsDownloaded && !IsAppMissing
            && !IsUpdatingFirmware;
        CanLaunch = appLauncher.HasDotnetRuntime && IsDownloaded && !IsRunning && !IsUpdatingFirmware;
        _ = RefreshAppDetailsAsync(info);
        _ = RefreshFirmwareAsync(info);
    }

    private async Task RefreshFirmwareAsync(DeviceIdentity? info)
    {
        if (IsUpdatingFirmware || IsFirmwareUpdateFinished)
            return;

        firmwareRequest?.Cancel();
        firmwareRequest = null;
        if (info is null)
        {
            ShowFirmwarePackage(null, info);
            return;
        }

        var request = new CancellationTokenSource();
        firmwareRequest = request;
        try
        {
            var package = await appLauncher.FindFirmwarePackageAsync(info, request.Token);
            if (!request.IsCancellationRequested)
                ShowFirmwarePackage(package, info);
        }
        catch (OperationCanceledException)
        {
        }
        catch (AppVersionNotFoundException) when (!request.IsCancellationRequested)
        {
            ShowFirmwarePackage(null, info);
        }
        catch (DeviceAppException ex) when (!request.IsCancellationRequested)
        {
            ShowFirmwarePackage(null, info);
            FirmwareText = $"Firmware updates could not be checked. {ex.Message}";
        }
    }

    private void ShowFirmwarePackage(FirmwarePackage? package, DeviceIdentity? info)
    {
        FirmwarePackage = package;
        IsFirmwareUpdateAvailable = false;
        CanWriteFirmware = false;
        FirmwareConfirmationText = string.Empty;
        FirmwareText = info is null ? string.Empty : "No firmware is published for this device.";
        if (package is null || info is null)
            return;

        var available = package.Version.ToNormalizedString();
        var comparison = CompareFirmware(info.FirmwareVersion, package.Version);
        if (comparison >= 0)
        {
            FirmwareText = comparison == 0
                ? $"This device runs firmware {info.FirmwareVersion}, the latest available."
                : $"This device runs firmware {info.FirmwareVersion}, newer than the latest release, {available}.";
            return;
        }

        FirmwareText = $"This device runs firmware {info.FirmwareVersion}. Firmware {available} is available.";
        FirmwareConfirmationText =
            $"Firmware {available} is published by the authors of {info.DeviceName}, not by Regulator. "
                + $"Writing it replaces the firmware of the device on {PortName}. "
                + "Keep the device connected until the update completes.";
        IsFirmwareUpdateAvailable = true;
        CanWriteFirmware = !IsRunning;
    }

    private static int CompareFirmware(HarpVersion firmwareVersion, NuGetVersion packageVersion)
    {
        var major = firmwareVersion.Major.GetValueOrDefault().CompareTo(packageVersion.Major);
        return major != 0 ? major : firmwareVersion.Minor.GetValueOrDefault().CompareTo(packageVersion.Minor);
    }

    /// <summary>
    /// Checks the specified firmware image file against the identified device and offers to write
    /// it if it supports the device.
    /// </summary>
    public void SelectFirmwareFile(string path)
    {
        var info = Info;
        ClearSelectedFirmwareFile();
        var fileName = Path.GetFileName(path);
        if (info is null)
        {
            FirmwareFileText = $"{fileName} cannot be checked until the device on {PortName} is identified.";
            return;
        }

        if (!DeviceFirmwareUpdater.TryReadFirmwareFile(path, out var firmware))
        {
            FirmwareFileText = $"{fileName} does not follow the Harp firmware naming convention, "
                + "so it cannot be checked against this device.";
            return;
        }

        var metadata = firmware.Metadata;
        if (!metadata.Supports(info.DeviceName, info.HardwareVersion))
        {
            FirmwareFileText = $"{fileName} is firmware for {metadata.DeviceName} with hardware version "
                + $"{metadata.HardwareVersion}, but this device is {info.DeviceName} with hardware version "
                + $"{info.HardwareVersion}.";
            return;
        }

        if (!DeviceFirmwareUpdater.CanWrite(firmware))
        {
            FirmwareFileText = $"Firmware images of type {Path.GetExtension(fileName)} cannot be written yet.";
            return;
        }

        var version = metadata.PrereleaseVersion is { } preview
            ? $"{metadata.FirmwareVersion} preview {preview}"
            : metadata.FirmwareVersion.ToString();
        var comparison = metadata.FirmwareVersion < info.FirmwareVersion
            ? $" This is older than the firmware the device runs, {info.FirmwareVersion}."
            : metadata.FirmwareVersion == info.FirmwareVersion
                ? " This is the version the device runs."
                : string.Empty;
        SelectedFirmwareFile = firmware;
        FirmwareFileText = $"{fileName} contains firmware {version} for {metadata.DeviceName}.{comparison} "
            + "Regulator cannot confirm where this file came from. "
            + $"Writing it replaces the firmware of the device on {PortName}. "
            + "Keep the device connected until the update completes.";
        CanWriteFirmwareFile = true;
    }

    private void ClearSelectedFirmwareFile()
    {
        SelectedFirmwareFile = null;
        FirmwareFileText = string.Empty;
        CanWriteFirmwareFile = false;
    }

    private Task WriteReleaseFirmwareAsync()
    {
        var info = Info;
        var package = FirmwarePackage;
        return info is null || package is null
            ? Task.CompletedTask
            : WriteFirmwareAsync(cancellationToken =>
            {
                FirmwareStatus = DownloadingStatus;
                return appLauncher.DownloadFirmwareAsync(info, package, cancellationToken);
            });
    }

    private Task WriteSelectedFirmwareFileAsync()
    {
        var firmware = SelectedFirmwareFile;
        return firmware is null
            ? Task.CompletedTask
            : WriteFirmwareAsync(_ => Task.FromResult(firmware));
    }

    private Task RetryFirmwareAsync()
    {
        var firmware = recoveryFirmware;
        return firmware is null
            ? Task.CompletedTask
            : WriteFirmwareAsync(_ => Task.FromResult(firmware), forceUpdate: true);
    }

    private async Task WriteFirmwareAsync(Func<CancellationToken, Task<FirmwareFile>> getFirmware, bool forceUpdate = false)
    {
        recoveryAttempts = forceUpdate ? recoveryAttempts + 1 : 0;
        CanWriteFirmware = false;
        CanWriteFirmwareFile = false;
        CanRetryFirmware = false;
        IsUpdatingFirmware = true;
        IsFirmwareResetDone = forceUpdate;
        IsFirmwareUpdateFinished = false;
        FirmwareProgress = 0;
        FirmwareHelpUrl = null;
        RefreshAppState();
        var update = new CancellationTokenSource();
        firmwareUpdate = update;
        FirmwareFile? firmware = null;
        try
        {
            firmware = await getFirmware(update.Token);
            var portName = PortName;
            var progress = new Progress<UpdateProgress>(ReportFirmwareProgress);
            await Task.Run(
                () => DeviceFirmwareUpdater.UpdateAsync(portName, firmware, forceUpdate, progress, update.Token),
                update.Token);
            EndRecovery();
            FirmwareStatus = WaitingForDeviceStatus;
            if (await Task.Run(() => DeviceFirmwareUpdater.WaitUntilReadyAsync(portName)))
            {
                var probe = await Task.Run(() => DeviceProbe.ProbeAsync(portName, ProbeTimeoutMilliseconds));
                Info = probe.Identity ?? Info;
                FirmwareStatus = $"The update completed. This device runs firmware {Info?.FirmwareVersion}.";
            }
            else
            {
                FirmwareStatus = "The firmware was written, but the device did not answer afterwards. "
                    + "Disconnect and reconnect it.";
            }
        }
        catch (OperationCanceledException) when (!IsFirmwareResetDone)
        {
            FirmwareStatus = "The update was canceled. The device was not changed.";
        }
        catch (DeviceAppException ex)
        {
            FirmwareStatus = $"Download failed. {ex.Message}";
        }
        catch (BootselRequestIgnoredException ex)
        {
            ShowRecoverableFailure(ex.Message, firmware,
                "Reconnect the device while holding its BOOTSEL button, then release it and select Retry.");
        }
        catch (BootselAccessException ex)
        {
            ShowRecoverableFailure(ex.Message, firmware,
                "The device is in BOOTSEL mode, and its previous firmware is still installed. "
                    + "Set up this computer for updating Pico devices, then select Retry.");
            FirmwareHelpUrl ??= ToolkitUpdateGuideUrl;
        }
        catch (AmbiguousBootselDeviceException ex)
        {
            ShowRecoverableFailure(ex.Message, firmware,
                "Disconnect the other devices in BOOTSEL mode, then select Retry.");
        }
        catch (UnsupportedImageException ex)
        {
            FirmwareStatus = $"The update failed. {ex.Message}";
        }
        catch (DllNotFoundException)
        {
            FirmwareStatus = "The update failed. Updating a Pico device needs the libusb library, which was not found. "
                + "On Linux, install the libusb-1.0 package of the distribution.";
        }
        catch (Exception ex) when (IsFirmwareResetDone)
        {
            ShowRecoverableFailure(ex.Message, firmware,
                "The device may be waiting in its bootloader. Keep it connected and select Retry.");
        }
        catch (Exception ex)
        {
            FirmwareStatus = $"The update failed. {ex.Message}";
        }
        finally
        {
            firmwareUpdate = null;
            update.Dispose();
            IsUpdatingFirmware = false;
            IsFirmwareUpdateFinished = true;
        }

        RefreshAppState();
    }

    private void ShowRecoverableFailure(string cause, FirmwareFile? firmware, string instruction)
    {
        if (firmware is not null && recoveryAttempts < MaxRecoveryAttempts)
        {
            recoveryFirmware = firmware;
            IsFirmwareRecoveryPending = true;
            CanRetryFirmware = true;
            FirmwareStatus = $"The update failed. {cause} {instruction}";
        }
        else
        {
            EndRecovery();
            FirmwareStatus = $"The update failed. {cause} Disconnect the device and connect it again. "
                + "If it does not start, it has to be recovered by hand, as described in the firmware update guide.";
            FirmwareHelpUrl = ToolkitUpdateGuideUrl;
        }
    }

    private void EndRecovery()
    {
        recoveryFirmware = null;
        IsFirmwareRecoveryPending = false;
        CanRetryFirmware = false;
    }

    private void ReportFirmwareProgress(UpdateProgress progress)
    {
        if (progress.Stage >= UpdateStage.Reset)
            IsFirmwareResetDone = true;

        FirmwareProgress = progress.Percent;
        FirmwareStatus = progress.Stage switch
        {
            UpdateStage.Connect => "Connecting to the device...",
            UpdateStage.Check => "Checking the firmware...",
            UpdateStage.Reset => "Restarting the device in its bootloader...",
            UpdateStage.Bootloader => "Connecting to the bootloader...",
            UpdateStage.Write => $"Writing the firmware... {progress.Percent}%",
            UpdateStage.Restart => "Restarting the device...",
            _ => FirmwareStatus
        };
    }

    private void ClearFirmwareResult()
    {
        ClearSelectedFirmwareFile();
        FirmwareHelpUrl = null;
        IsFirmwareUpdateFinished = false;
        FirmwareStatus = string.Empty;
        FirmwareProgress = 0;
        RefreshAppState();
    }

    private async Task RefreshAppDetailsAsync(DeviceIdentity? info)
    {
        appDetailsRequest?.Cancel();
        appDetailsRequest = null;
        IsAppMissing = false;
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
        catch (AppVersionNotFoundException) when (!request.IsCancellationRequested)
        {
            ShowAppDetails(null);
            IsAppMissing = true;
            CanDownload = false;
            AppDetailsStatus = $"No app is published for firmware {info.FirmwareVersion}.";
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
