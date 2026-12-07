using Company.FlyScan.Runtime;
using Company.FlyScan.Device;
using Company.Hardware.ControlCard;
using Company.Hmi.Contracts;
using Prism.Ioc;
using System.Windows;
using System.IO;
using System.Security.Principal;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("SharedControlPages.Smoke")]

namespace Company.FlyScan.Shell;

public partial class App : PrismApplication
{
    internal string CylinderConfigDirectory { get; init; } = Path.Combine(AppContext.BaseDirectory, "Config");
    internal Func<MotionConfiguration, string, Func<CylinderDefinition, CylinderSettings>,
        int, bool, FlyScanCylinderSession>? OpenCylinderSession { get; init; }
    internal Func<SecurityIdentifier, bool>? AuthorizeCylinderOperator { get; init; }

    public string SimulationJournalPath { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Company", "FlyScan", "Simulation", "run.json");

    protected override void RegisterTypes(IContainerRegistry registry)
    {
        var simulationDirectory = Path.GetDirectoryName(Path.GetFullPath(SimulationJournalPath))!;
        var backend = CylinderBackendConfiguration.Load(CylinderConfigDirectory);
        var mapping = Path.Combine(CylinderConfigDirectory, "FlyScan.Cylinders.json");
        var openSession = backend.IsNative ? OpenCylinderSession ?? NativeOpener() : null;
        var simulationConfig = Path.Combine(AppContext.BaseDirectory, "Config");
        var station = FlyScanStationConfiguration.Load(simulationConfig);
        var machine = new SimulatedMachine(
            station.ResolveMotionProfile(simulationConfig), station,
            Path.Combine(simulationDirectory, "cylinder-settings.json"),
            mapping, simulateCylinders: !backend.IsNative);
        registry.RegisterInstance(machine);
        var simulatedIo = new SimulatedIoMonitor(machine);
        registry.RegisterInstance(simulatedIo);
        registry.RegisterSingleton<SimulatedModePage>();
        registry.RegisterInstance(new FlyScanStorage(SimulationJournalPath));
        registry.RegisterInstance(new FlyScanHistory(Path.Combine(simulationDirectory, "history.sqlite"), cylinders: machine.Cylinders));
        ICylinderPageSource source = machine;
        IAxisPageSource axisSource = machine;
        IIoMonitor ioSource = simulatedIo;
        if (openSession is not null)
        {
            bool? currentAccountAllowed = null;
            var settingsPath = Path.Combine(simulationDirectory, "..", "InovanceCylinders", "cylinder-settings.json");
            var native = new NativeFlyScanWorkbench(backend, CylinderConfigDirectory, mapping, Path.GetFullPath(settingsPath),
                AuthorizeCylinderOperator ?? (group => (currentAccountAllowed ??= IsAuthorized(group)) == true),
                openSession, action => Dispatcher.BeginInvoke(action));
            source = native;
            if (native.AxisAndIoEnabled)
            {
                axisSource = native;
                ioSource = new NativeIoMonitor(native);
            }
        }
        registry.RegisterInstance(source);
        registry.RegisterInstance(axisSource);
        registry.RegisterInstance(ioSource);
        registry.RegisterSingleton<FlyScanCylinderPage>();
        registry.RegisterSingleton<FlyScanAxisPage>();
    }

    protected override Window CreateShell() => Container.Resolve<MainWindow>();

    private static Func<MotionConfiguration, string, Func<CylinderDefinition, CylinderSettings>,
        int, bool, FlyScanCylinderSession> NativeOpener()
    {
#if FLYSCAN_NATIVE_CYLINDERS
        return Company.FlyScan.Inovance.InovanceCylinders.Open;
#else
        throw new InvalidOperationException("当前 FlyScan 为仿真构建。汇川气缸需要部署包含原生驱动的 FlyScan 构建。");
#endif
    }

    private static bool IsAuthorized(SecurityIdentifier group)
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.Groups?.Contains(group) == true && new WindowsPrincipal(identity).IsInRole(group);
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Container.Resolve<SimulatedMachine>().Dispose();
        Container.Resolve<FlyScanHistory>().Dispose();
        base.OnExit(e);
    }
}

public sealed record FlyScanStorage(string JournalPath);
