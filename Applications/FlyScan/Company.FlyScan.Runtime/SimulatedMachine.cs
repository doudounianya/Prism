using Company.FlyScan.Device;
using Company.Hardware.ControlCard;
using Company.Platform.Shared.Login;
using Company.Platform.Shared.Model;
using System.ComponentModel;

namespace Company.FlyScan.Runtime;

/// <summary>本机 G2 仿真运行入口。命令与模拟反馈在宿主调度线程串行执行。</summary>
public sealed partial class SimulatedMachine : INotifyPropertyChanged, IAxisPageSource, IDisposable
{
    private readonly SimulatedMotionCard _simulation;
    private readonly FlyScanDeviceService _device;
    private CurrentUser _user = new();
    private bool _connected = true, _confirmed = true, _initialized;
    private int _mode, _status;
    private bool _disposed;
    private AxisId? _joggedAxis;

    public static IReadOnlyList<SimulationRole> Roles { get; } =
    [
        new("访客", null), new("操作员", UserRole.Operator), new("设备工程师", UserRole.EquipmentEngineer),
        new("工艺工程师", UserRole.ProcessEngineer), new("管理员", UserRole.Administrator)
    ];
    public static IReadOnlyList<SimulationMode> Modes { get; } =
    [
        new(0, "手动模式"), new(20, "自动模式"), new(10, "维护模式")
    ];
    public static IReadOnlyList<SimulationMode> States { get; } =
    [
        new(0, "停止"), new(10, "故障"), new(20, "暂停"), new(30, "调试"),
        new(40, "初始化"), new(50, "运行"), new(60, "维护任务"), new(70, "急停")
    ];

    public SimulatedMachine(string profilePath, string? cylinderSettingsPath = null,
        string? cylinderMappingPath = null, bool simulateCylinders = true)
        : this(profilePath, FlyScanStationConfiguration.LoadDefault(), cylinderSettingsPath, cylinderMappingPath, simulateCylinders) { }

    public SimulatedMachine(string profilePath, FlyScanStationConfiguration station, string? cylinderSettingsPath,
        string? cylinderMappingPath, bool simulateCylinders)
    {
        var profile = MotionConfigurationFile.Load(profilePath);
        (_scanCoordinate, _scanAxes) = station.Bind(profile);
        profile.Enabled = true;
        profile.AllowNativeHardware = false;
        Cylinders = !simulateCylinders ? [] : cylinderMappingPath is null
            ? Array.AsReadOnly(new CylinderDefinition[] { new(1, "仿真双作用气缸", new(2, 0, 1, 0, 1)) })
            : CylinderIoConfiguration.Load(cylinderMappingPath);
        profile.InputBankCount = Math.Max(Math.Max(profile.InputBankCount, GeneralIoBank + 1),
            Cylinders.Select(item => Math.Max(item.Io.RetractInput.Bank, item.Io.ExtendInput.Bank) + 1).DefaultIfEmpty().Max());
        profile.OutputBankCount = Math.Max(Math.Max(profile.OutputBankCount, GeneralIoBank + 1),
            Cylinders.Select(item => Math.Max(item.Io.RetractOutput.Bank, item.Io.ExtendOutput.Bank) + 1).DefaultIfEmpty().Max());
        _simulation = new SimulatedMotionCard(profile, _clock);
        _device = _simulation.Device;
        _cylinders = Cylinders.ToDictionary(cylinder => cylinder.Number, cylinder => CreateCylinder(cylinder, cylinderSettingsPath));
        TickCylinder();
        Axes = Array.AsReadOnly(profile.Axes);
        Coordinates = Array.AsReadOnly(profile.Coordinates);
        Synchronizations = Array.AsReadOnly(profile.Synchronizations);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public IReadOnlyList<AxisConfiguration> Axes { get; }
    public IReadOnlyList<CoordinateConfiguration> Coordinates { get; }
    public IReadOnlyList<SynchronizationConfiguration> Synchronizations { get; }
    public bool CardConnected => !_disposed && _connected;
    public int? Mode => CardConnected && _confirmed ? _mode : null;
    public int? Status => CardConnected && _confirmed ? _status : null;
    public long ContextVersion { get; private set; }
    public bool Initialized => _initialized;
    public bool IsLoggedIn => RoleAccessRules.IsLoggedIn(_user);
    public string Actor => Roles.FirstOrDefault(item => (int?)item.Role == _user.Role)?.Name ?? "访客";
    public bool CanConfigure => RoleAccessRules.CanConfigureEquipment(_user);
    public bool CanAdjust => !_disposed && _scanOwner is null && _device.IsInitialized && CanConfigure && Mode == 0 && Status == 30;

    string IAxisPageSource.AxisDeviceName => "IMC30G-E 仿真";
    bool IAxisPageSource.IsAxisSimulation => true;
    bool IAxisPageSource.SupportsHoming => true;
    Task<(bool Accepted, string Message)> IAxisPageSource.OperateAxisAsync(AxisId axis, string action,
        double position, long contextVersion, CancellationToken hold)
    {
        if (contextVersion != ContextVersion || hold.IsCancellationRequested)
            return Task.FromResult((false, "操作条件已变化，请重新操作。"));
        bool accepted = TryOperateAxis(axis, action, out var message, position);
        return Task.FromResult((accepted, message));
    }

    Task IAxisPageSource.ReleaseAxisJogAsync()
    {
        ReleaseJog();
        return Task.CompletedTask;
    }

    public void SelectRole(UserRole? role)
    {
        if ((_user.Id == 0 && role is null) || (_user.Id > 0 && (int?)role == _user.Role)) return;
        _user = role is null ? new() : new() { Id = 1, UserName = "仿真账号", Role = (int)role };
        InvalidateAccess();
    }

    /// <summary>测试入口模拟控制端报告的状态。普通页面浏览页签不调用它。</summary>
    public void SetFeedback(int mode, int status)
    {
        if (!Modes.Any(x => x.Code == mode) || !States.Any(x => x.Code == status))
            throw new ArgumentOutOfRangeException(nameof(status), "未知仿真模式或状态。");
        if (_confirmed && _mode == mode && _status == status) return;
        _confirmed = true;
        _mode = mode;
        _status = status;
        if (status == 40) _initialized = false;
        InvalidateAccess();
    }

    public void LoseFeedback()
    {
        if (!_confirmed) return;
        _confirmed = false;
        InvalidateAccess();
    }

    public void SetCardConnected(bool connected)
    {
        if (_disposed || _connected == connected) return;
        _connected = connected;
        InvalidateAccess();
    }

    public void CompleteInitialization()
    {
        if (Mode != 0 || Status != 40) return;
        _initialized = true;
        SetFeedback(0, 0);
    }

    public bool IsFollower(AxisId id) => Synchronizations.Any(x => x.Enabled && x.SlaveAxis == id);

    public AxisState? ReadAxis(AxisId id) =>
        CardConnected && _confirmed ? _device.ReadAxis(id) : null;

    public bool CanOperate(AxisId axis)
    {
        var state = ReadAxis(axis);
        return CanAdjust && !IsFollower(axis) && state is { EmergencyStop: false, Mapped: true };
    }

    private void InvalidateAccess()
    {
        ++ContextVersion;
        ReleaseJog();
        _device.Stop(null, Status == 70 ? StopMode.Immediate : StopMode.Decelerate, out _);
        TickCylinder();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    public string RequestModeAction(string action)
    {
        if (!CanRequest(action)) return "当前仿真反馈或角色不允许操作。";
        switch (action)
        {
            case "DebugEnter":
                SetFeedback(0, 30);
                break;
            case "DebugExit":
                SetFeedback(0, 0);
                break;
            case "Initialize":
                SetFeedback(0, 40);
                break;
            case "Stop":
                if (!_device.Stop(null, StopMode.Decelerate, out var explanation)) return explanation;
                SetFeedback(_mode, 0);
                break;
        }
        return "仿真状态已更新。";
    }

    public bool CanRequest(string action) => !_disposed && IsLoggedIn && action switch
    {
        "DebugEnter" => CanConfigure && Mode == 0 && Status == 0,
        "DebugExit" => CanConfigure && Mode == 0 && Status == 30,
        "Initialize" => Mode == 0 && Status == 0,
        "Stop" => (Mode, Status) is (0, 40) or (20, 50),
        _ => false
    };

    public bool TryOperateAxis(AxisId id, string action, out string message, double position = 0)
    {
        if (!CanAdjust || IsFollower(id) || ReadAxis(id) is not { EmergencyStop: false, Mapped: true } state)
        {
            message = "需手动调试、有效反馈和对应角色；同步从轴不可独立操作。";
            return false;
        }
        if (_joggedAxis is not null && action != "Stop")
        {
            message = "请先松开点动。";
            return false;
        }
        if (action == "Stop") ReleaseJog();
        bool accepted = _device.OperateAxis(state, action, position, out var details);
        if (accepted && action is ("Positive" or "Negative")) _joggedAxis = id;
        message = accepted ? "仿真请求已接受，以运动卡仿真反馈为准。" : details;
        return accepted;
    }

    public void ReleaseJog()
    {
        if (_joggedAxis is not { } axis) return;
        if (_device.Stop(axis, StopMode.Decelerate, out _)) _joggedAxis = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        foreach (var cylinder in _cylinders.Values)
            cylinder.Block.Tick(CardConnected, allowMotion: false);
        _disposed = true;
        _scanOwner = null;
        ReleaseJog();
        _device.Dispose();
        _sampleIo?.Device.Dispose();
        _sampleIo = null;
    }
}

public sealed record SimulationRole(string Name, UserRole? Role);
public sealed record SimulationMode(int Code, string Name);
