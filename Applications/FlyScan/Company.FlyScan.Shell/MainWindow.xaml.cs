using Company.FlyScan.Runtime;
using Company.Hmi.Contracts;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Company.FlyScan.Shell;

public partial class MainWindow : Window
{
    private readonly SimulatedIoMonitor _monitor;
    private readonly SimulatedMachine _machine;
    private readonly string? _historyLocation;
    private readonly CancellationTokenSource _preload = new();
    private readonly DispatcherTimer _axisRefresh = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly DispatcherTimer _cylinderRefresh = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly DispatcherTimer _summaryRefresh = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly NativeFlyScanWorkbench? _nativeCylinders;
    private bool _cylinderClosePending, _cylindersClosed;

    public MainWindow(SimulatedIoMonitor monitor, SimulatedMachine machine, SimulatedModePage mode,
        FlyScanAxisPage axis, FlyScanCylinderPage cylinder, ICylinderPageSource cylinderSource, IIoMonitor io,
        FlyScanStorage storage, FlyScanHistory history)
    {
        _monitor = monitor;
        _machine = machine;
        _nativeCylinders = cylinderSource as NativeFlyScanWorkbench;
        ModeDisplay = mode;
        _historyLocation = Path.GetDirectoryName(storage.JournalPath);
        InitializeComponent();
        ParameterPages.SelectedIndex = AlarmPages.SelectedIndex = ProductionPages.SelectedIndex = 0;
        DataContext = _monitor;
        IoPage.DataContext = io;
        RetainSelection<IIoSignal>(IoPage, signal => signal.LogicalId);
        ModePage.DataContext = mode;
        AxisPage.DataContext = axis;
        CylinderPage.DataContext = cylinder;
        CylinderSensorSimulation.DataContext = cylinder;
        if (_nativeCylinders is not null)
        {
            Title = _nativeCylinders.AxisAndIoEnabled ? "飞拍 · 汇川设备调试" : "飞拍 · 气缸实机调试";
            CylinderSensorSimulation.Visibility = Visibility.Collapsed;
            CylinderPage.VirtualSensorHint = "实机到位来自汇川 DI";
            Closing += CloseNativeCylinderSession;
        }
        SimulationRole.ItemsSource = SimulatedMachine.Roles;
        SimulationMode.ItemsSource = SimulatedMachine.Modes;
        SimulationStatus.ItemsSource = SimulatedMachine.States;
        SimulationRole.SelectedIndex = SimulationMode.SelectedIndex = SimulationStatus.SelectedIndex = 0;
        SetupHistoryPages(history);
        FlySettings.DataContext = new SettingsDisplay(_historyLocation, machine.Actor);
        ScanPage.Initialize(machine, storage.JournalPath, history, monitor);
        ScanPage.AxisPageRequested += (_, _) => NavigateParameters("AxisParameterView");
        AxisPage.ParameterPageRequested += NavigateParameters;
        CylinderPage.ParameterPageRequested += NavigateParameters;
        _axisRefresh.Tick += async (_, _) =>
        {
            await axis.RefreshAsync();
            if (io is NativeIoMonitor nativeIo) nativeIo.Refresh();
        };
        _axisRefresh.Start();
        _cylinderRefresh.Tick += (_, _) => machine.TickCylinder();
        if (_nativeCylinders is null) _cylinderRefresh.Start();
        ContentRendered += PreloadWorkspace;
        Closed += (_, _) =>
        {
            ContentRendered -= PreloadWorkspace;
            _preload.Cancel();
            _preload.Dispose();
            _axisRefresh.Stop();
            _summaryRefresh.Stop();
            _cylinderRefresh.Stop();
            axis.Dispose();
            cylinder.Dispose();
            ScanPage.Dispose();
            machine.Dispose();
            monitor.Dispose();
        };
    }

    public SimulatedMachine Machine => _machine;
    public bool IsNativeCylinderWorkbench => _nativeCylinders is not null;
    public string WorkbenchDetail => _nativeCylinders is null ? "仿真" :
        _nativeCylinders.AxisAndIoEnabled ? "设备调试 · 飞拍流程仿真" : "气缸实机 · 其余仿真";
    public SimulatedModePage ModeDisplay { get; }
    public ToggleButton ScanConnectionInput => ScanPage.ConnectedSignal;

    private async void CloseNativeCylinderSession(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_cylindersClosed || _nativeCylinders is null) return;
        e.Cancel = true;
        if (_cylinderClosePending) return;
        _cylinderClosePending = true;
        try
        {
            _cylindersClosed = await _nativeCylinders.TryCloseAsync();
            if (_cylindersClosed)
                _ = Dispatcher.BeginInvoke(new Action(Close));
            else
                MessageBox.Show(this, "轴停止或气缸输出关闭尚未确认。通信恢复后请重试退出。", "汇川会话",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _cylinderClosePending = false; }
    }

    private void NavigateParameters(string target)
    {
        Pages.SelectedItem = ParametersTab;
        ParameterPages.SelectedItem = target == "CylinderParameterView" ? CylinderTab : AxisTab;
    }

    private void RoleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: SimulationRole role })
        {
            _machine.SelectRole(role.Role);
            if (FlySettings is not null) FlySettings.DataContext = new SettingsDisplay(_historyLocation, _machine.Actor);
        }
    }

    private void ApplyFeedbackClicked(object sender, RoutedEventArgs e)
    {
        if (SimulationMode.SelectedItem is SimulationMode mode && SimulationStatus.SelectedItem is SimulationMode status)
            _machine.SetFeedback(mode.Code, status.Code);
    }

    private void LoseFeedbackClicked(object sender, RoutedEventArgs e) => _machine.LoseFeedback();
    private void CompleteInitializationClicked(object sender, RoutedEventArgs e) => _machine.CompleteInitialization();

    private void DisconnectClicked(object sender, RoutedEventArgs e)
    {
        if (_monitor.SelectedDevice is { } device) _monitor.SetConnection(device, connected: false);
    }

    private void ReconnectClicked(object sender, RoutedEventArgs e)
    {
        if (_monitor.SelectedDevice is { } device) _monitor.SetConnection(device, connected: true);
    }

    private sealed record SettingsDisplay(string? HistoryLocation, string Actor);
}
