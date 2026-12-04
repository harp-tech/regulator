using System;
using System.Collections.Generic;
using System.Reactive;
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

    private readonly DeviceAppLauncher appLauncher;

    private string status = string.Empty;

    public ComPortViewModel(string portName, DeviceAppLauncher launcher)
    {
        PortName = portName;
        appLauncher = launcher;

        Download = ReactiveCommand.CreateFromTask(
            DownloadAsync,
            this.WhenAnyValue(port => port.CanDownload));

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

    [Reactive] public partial string Provenance { get; set; } = string.Empty;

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
        Provenance = DescribeProvenance(info);
    }

    private string DescribeProvenance(DeviceIdentity? info)
    {
        if (info is null)
            return string.Empty;

        var provenance = appLauncher.GetProvenance(info);
        if (provenance is null)
            return DescribeAvailability(info);

        var lines = new List<string>
        {
            $"Package: {provenance.PackageId} {provenance.Version}",
            $"Sources: {string.Join(", ", provenance.Sources)}"
        };

        if (provenance.Authors is null)
            lines.Add("Author, license and project details become available once downloaded.");
        else
        {
            lines.Add($"Authors: {provenance.Authors}");
            if (provenance.License is not null)
            {
                lines.Add(provenance.LicenseType == "file"
                    ? $"License: {provenance.License}, included in the package"
                    : $"License: {provenance.License}");
            }
            if (provenance.ProjectUrl is not null)
                lines.Add($"Project: {provenance.ProjectUrl}");
            if (provenance.RequiresLicenseAcceptance)
                lines.Add("This package asks that its license terms be accepted before use.");
        }

        return string.Join(Environment.NewLine, lines);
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
        return string.IsNullOrEmpty(StatusDetail) ? PortName : $"{PortName}\t{StatusDetail}";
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
            Status = info.Describe();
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
