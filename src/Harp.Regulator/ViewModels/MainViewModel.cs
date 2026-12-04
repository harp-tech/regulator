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

public partial class MainViewModel : ViewModelBase
{
    private const string ProbingStatus = "Probing...";

    private const int ProbeTimeoutMilliseconds = 500;

    private const string ReadingRegistryStatus = "Reading the device registry...";

    private readonly DeviceAppLauncher appLauncher = new();

    private readonly Subject<ComPortViewModel?> probeRequests = new();

    private ProbingPort? probingPort;

    private Task registryUpdate = Task.CompletedTask;

    private readonly Task dotnetRuntimeCheck;

    public ObservableCollection<ComPortViewModel> Ports { get; } = new();

    [Reactive] public partial ComPortViewModel? SelectedPort { get; set; }

    [Reactive] public partial string RegistryStatus { get; private set; } = string.Empty;

    [Reactive] public partial bool IsDotnetRuntimeMissing { get; private set; }

    public string DotnetRuntimeMissingMessage { get; } =
        $"Device apps need the .NET runtime, version {DeviceAppLauncher.RequiredDotnetRuntimeMajorVersion} or later, "
        + "which was not found on this computer. Install it, then restart Regulator.";

    public string AppVersion { get; } = GetAppVersion();

    public ReactiveCommand<Unit, Unit> RefreshPorts { get; }

    public MainViewModel()
    {
        RefreshPorts = ReactiveCommand.CreateFromTask(RefreshAsync);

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
        RegistryStatus = ReadingRegistryStatus;
        string status;
        try
        {
            var registry = await DeviceRegistryReader.ReadAsync();
            appLauncher.Registry = registry;
            status = $"Registry: {registry.Source}";
        }
        catch (DeviceRegistryException ex)
        {
            status = ex.Message;
            if (DeviceRegistryReader.TryReadCache(out var cached))
            {
                appLauncher.Registry = cached;
                status = $"Registry: {cached.Source}. {status}";
            }
        }

        RegistryStatus = status;
    }

    private IObservable<(ComPortViewModel Port, string Status, DeviceIdentity? Info)> ProbePort(ComPortViewModel? port)
    {
        RestoreAbandonedProbe();
        if (port is null || appLauncher.IsRunning(port.PortName))
            return Observable.Empty<(ComPortViewModel, string, DeviceIdentity?)>();

        probingPort = new ProbingPort(port, port.Status, port.Info);
        port.Status = ProbingStatus;
        port.Info = null;
        port.RefreshAppState();
        var appChecks = Task.WhenAll(registryUpdate, dotnetRuntimeCheck);
        return Observable
            .FromAsync(async cancellationToken =>
            {
                var result = await DeviceProbe.ProbeAsync(port.PortName, ProbeTimeoutMilliseconds, cancellationToken);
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
            { Identity: { } identity } => identity.Describe(),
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
        var runningPorts = Ports
            .Where(port => appLauncher.IsRunning(port.PortName))
            .ToDictionary(port => port.PortName);
        Ports.Clear();
        foreach (var portName in PortDiscovery.GetCandidatePortNames())
        {
            Ports.Add(runningPorts.TryGetValue(portName, out var port)
                ? port
                : new ComPortViewModel(portName, appLauncher));
        }

        SelectedPort = Ports.FirstOrDefault(port => port.PortName == selectedPortName);
    }

    record ProbingPort(ComPortViewModel Port, string PreviousStatus, DeviceIdentity? PreviousInfo);
}
