using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Reflection;
using System.Threading.Tasks;
using Harp.Regulator.Services;
using Harp.Toolkit;
using ReactiveUI.Reactive;
using ReactiveUI.SourceGenerators;
using static ReactiveUI.Binding.Reactive.ReactiveUIBindingExtensions;

namespace Harp.Regulator.ViewModels;

internal partial class MainViewModel : ViewModelBase
{
    private const string ProbingStatus = "Probing...";

    private const int ProbeTimeoutMilliseconds = 500;

    private const string ReadingRegistryStatus = "Reading the device registry...";

    private const int FirmwareModeIndex = 1;

    private readonly DeviceAppLauncher appLauncher = new();

    private readonly Subject<ComPortViewModel?> probeRequests = new();

    private ProbingPort? probingPort;

    private Task registryUpdate = Task.CompletedTask;

    private readonly Task dotnetRuntimeCheck;

    public ObservableCollection<ComPortViewModel> Ports { get; } = new();

    [Reactive] public partial ComPortViewModel? SelectedPort { get; set; }

    [Reactive] public partial string RegistryStatus { get; private set; } = string.Empty;

    [Reactive] public partial string RegistrySource { get; private set; } = string.Empty;

    [Reactive] public partial Uri? RegistrySourceUrl { get; private set; }

    [Reactive] public partial bool IsDotnetRuntimeMissing { get; private set; }

    [Reactive] public partial int ModeIndex { get; set; }

    [Reactive] public partial bool IsFirmwareMode { get; private set; }

    [Reactive] public partial bool HasFirmwareUpdates { get; private set; }

    public ReactiveCommand<Unit, Unit> ShowFirmwareMode { get; }

    public string DotnetRuntimeMissingMessage { get; } =
        $"Device apps need the .NET runtime, version {DeviceAppLauncher.RequiredDotnetRuntimeMajorVersion} or later, "
        + "which was not found on this computer. Install it, then restart Regulator.";

    public string AppVersion { get; } = GetAppVersion();

    public ReactiveCommand<Unit, Unit> RefreshPorts { get; }

    public MainViewModel()
    {
        RefreshPorts = ReactiveCommand.CreateFromTask(RefreshAsync);
        ShowFirmwareMode = ReactiveCommand.Create(() => { ModeIndex = FirmwareModeIndex; });

        this.WhenAnyValue(viewModel => viewModel.ModeIndex)
            .Subscribe(index => IsFirmwareMode = index == FirmwareModeIndex);

        this.WhenAnyValue(viewModel => viewModel.SelectedPort)
            .Merge(probeRequests)
            .Select(ProbePort)
            .Switch()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(probed =>
            {
                probed.Port.Status = probed.Status;
                probed.Port.Info = probed.Info;
                probed.Port.RefreshAppState();
            });

        Observable.FromEvent<string>(
                handler => appLauncher.AppExited += handler,
                handler => appLauncher.AppExited -= handler)
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(portName =>
            {
                var port = Ports.FirstOrDefault(port => port.PortName == portName);
                if (port is null)
                    return;

                if (port == SelectedPort)
                    probeRequests.OnNext(port);
                else
                    port.RefreshAppState();
            });

        dotnetRuntimeCheck = CheckDotnetRuntimeAsync();
        RefreshPorts.Execute().Subscribe();
    }

    private async Task CheckDotnetRuntimeAsync()
    {
        await appLauncher.CheckDotnetRuntimeAsync();
        IsDotnetRuntimeMissing = !appLauncher.HasDotnetRuntime;
        foreach (var port in Ports)
        {
            port.RefreshAppState();
        }
    }

    private async Task RefreshAsync()
    {
        registryUpdate = UpdateRegistryAsync();
        RefreshPortList();
        await registryUpdate;
        foreach (var port in Ports)
        {
            port.RefreshAppState();
        }
    }

    private async Task UpdateRegistryAsync()
    {
        ShowRegistrySource(null);
        RegistryStatus = ReadingRegistryStatus;
        try
        {
            var registry = await DeviceRegistryReader.ReadAsync();
            appLauncher.Registry = registry;
            ShowRegistrySource(registry);
            RegistryStatus = string.Empty;
        }
        catch (DeviceRegistryException ex)
        {
            if (DeviceRegistryReader.TryReadCache(out var cached))
            {
                appLauncher.Registry = cached;
                ShowRegistrySource(cached);
            }

            RegistryStatus = ex.Message;
        }
    }

    private void ShowRegistrySource(DeviceRegistry? registry)
    {
        RegistrySource = registry?.Source ?? string.Empty;
        RegistrySourceUrl = Uri.TryCreate(RegistrySource, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
                ? uri
                : null;
    }

    /// <summary>
    /// Selects the specified port and waits until the device on it has been probed.
    /// </summary>
    public async Task SelectPortAsync(ComPortViewModel port)
    {
        SelectedPort = port;
        if (port.Status == ProbingStatus)
        {
            await port.Changed.FirstAsync(change =>
                change.PropertyName == nameof(ComPortViewModel.Status) && port.Status != ProbingStatus);
        }
    }

    private IObservable<(ComPortViewModel Port, string Status, DeviceIdentity? Info)> ProbePort(ComPortViewModel? port)
    {
        RestoreAbandonedProbe();
        if (port is null || appLauncher.IsRunning(port.PortName) || port.IsUpdatingFirmware
            || port.IsFirmwareRecoveryPending)
            return Observable.Empty<(ComPortViewModel, string, DeviceIdentity?)>();

        probingPort = new ProbingPort(port, port.Status, port.Info);
        port.Status = ProbingStatus;
        port.Info = null;
        port.RefreshAppState();
        var appChecks = Task.WhenAll(registryUpdate, dotnetRuntimeCheck);
        var portName = port.PortName;
        return Observable
            .FromAsync(async cancellationToken =>
            {
                var result = await Task.Run(
                    () => DeviceProbe.ProbeAsync(portName, ProbeTimeoutMilliseconds, cancellationToken),
                    cancellationToken);
                await appChecks.WaitAsync(cancellationToken);
                return result;
            })
            .Select(result => (port, DescribeProbeResult(result), result.Identity))
            .Catch((Exception ex) => ex is OperationCanceledException
                ? Observable.Empty<(ComPortViewModel, string, DeviceIdentity?)>()
                : Observable.Return((port, ex.Message, (DeviceIdentity?)null)));
    }

    private void RestoreAbandonedProbe()
    {
        var abandoned = probingPort;
        probingPort = null;
        if (abandoned is null || abandoned.Port.Status != ProbingStatus)
            return;

        abandoned.Port.Status = abandoned.PreviousStatus;
        abandoned.Port.Info = abandoned.PreviousInfo;
        abandoned.Port.RefreshAppState();
    }

    private static string GetAppVersion()
    {
        var version = typeof(MainViewModel).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        return version is null ? string.Empty : $"v{version.Split('+')[0]}";
    }

    private static string DescribeProbeResult(DeviceProbeResult result)
    {
        return result switch
        {
            { Identity: not null } => string.Empty,
            { Status: DeviceProbeStatus.NotResponding } =>
                "No response. May not be a Harp device, or still starting up.",
            { Status: DeviceProbeStatus.PortUnavailable, Exception: UnauthorizedAccessException } =>
                "Port could not be opened. Another application may be using it, "
                    + "or the current user may lack permission.",
            { Status: DeviceProbeStatus.PortUnavailable } =>
                "Port could not be opened. It may have been disconnected. Try refreshing the list.",
            _ => result.Exception?.Message ?? string.Empty
        };
    }

    private void RefreshPortList()
    {
        var selectedPortName = SelectedPort?.PortName;
        var busyPorts = Ports
            .Where(port => appLauncher.IsRunning(port.PortName) || port.IsUpdatingFirmware
                || port.IsFirmwareRecoveryPending)
            .ToDictionary(port => port.PortName);
        Ports.Clear();
        foreach (var portName in PortDiscovery.GetCandidatePortNames())
        {
            Ports.Add(busyPorts.TryGetValue(portName, out var port)
                ? port
                : CreatePort(portName));
        }

        SelectedPort = Ports.FirstOrDefault(port => port.PortName == selectedPortName);
        UpdateFirmwareIndicator();
    }

    private ComPortViewModel CreatePort(string portName)
    {
        var port = new ComPortViewModel(portName, appLauncher);
        port.WhenAnyValue(changed => changed.IsFirmwareUpdateAvailable)
            .Subscribe(_ => UpdateFirmwareIndicator());
        return port;
    }

    private void UpdateFirmwareIndicator()
    {
        HasFirmwareUpdates = Ports.Any(port => port.IsFirmwareUpdateAvailable);
    }

    record ProbingPort(ComPortViewModel Port, string PreviousStatus, DeviceIdentity? PreviousInfo);
}
