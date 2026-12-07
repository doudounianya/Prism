using Company.Hardware.ControlCard;
using Company.Hmi.Contracts;
using System.ComponentModel;
using System.Globalization;

namespace Company.MotionBench.Runtime;

/// <summary>共用轴参数页在两轴测试台中的绑定和命令适配。</summary>
public sealed class MotionBenchAxisPage : IAxisParameterPage, INotifyPropertyChanged
{
    private readonly MotionBenchSession _session;
    private readonly Dictionary<AxisId, TargetRow[]> _rows;
    private BenchFeedback _feedback = new(false, [], null);
    private AxisOption _selected;
    private bool _visible;
    private int _selectedTab = 3;
    private long _selection;
    private CancellationTokenSource? _hold;
    private TargetRow? _active;

    public MotionBenchAxisPage(MotionBenchSession session, string deviceName)
    {
        _session = session;
        Devices = [new(deviceName)];
        Components = session.Axes.Select(axis => new AxisOption(axis)).ToArray();
        _selected = Components[0];
        _rows = Components.ToDictionary(axis => axis.Configuration.Axis, axis => new[]
        {
            new TargetRow(axis, relative: false), new TargetRow(axis, relative: true)
        });
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public IReadOnlyList<DeviceOption> Devices { get; }
    public DeviceOption SelectedDevice { get => Devices[0]; set { } }
    public IReadOnlyList<AxisOption> Components { get; }
    public AxisOption SelectedComponent
    {
        get => _selected;
        set
        {
            if (value is null || value == _selected || !Components.Contains(value)) return;
            ++_selection;
            _selected = value;
            _ = ReleaseJogAsync();
            Notify();
        }
    }
    public int SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (value is not (3 or 4) || value == _selectedTab) return;
            ++_selection;
            _selectedTab = value;
            Notify();
        }
    }
    private AxisId Axis => SelectedComponent.Configuration.Axis;
    private AxisState? State => _feedback.Axes.FirstOrDefault(item => item.Axis == Axis && item.Valid);
    private TargetRow CurrentRow => _rows[Axis][SelectedTab == 4 ? 1 : 0];
    public bool CanOperate => _visible && State is { Mapped: true, EmergencyStop: false };
    public bool CanUseControls => CanOperate;
    public bool ShowPositioning => true;
    public bool SupportsHoming => _session.SupportsHoming;
    public string PositionUnit => "mm";
    public string SpeedUnit => "mm/s";
    public string AccelerationUnit => "mm/s²";
    public string DecelerationUnit => AccelerationUnit;
    public string PositionColumnTitle => SelectedTab == 4 ? "相对位置" : "绝对位置";
    public string WriteModeText => CanOperate ? "测试台 · 手动操作" : "等待有效反馈";
    public string OperationMessage { get; private set; } = "";
    public Field EnableState => new(State?.Enable);
    public Field MotorState => EnableState;
    public Field HomeState => new(SupportsHoming ? State?.Homed : null);
    public Field OriginState => HomeState;
    public Field ErrorCode => new(State?.FaultCode);
    public Field StopState => new(State?.Busy);
    public Field NegativeState => new(null);
    public Field PositiveState => new(null);
    public Field ResetState => new(State?.Alarm);
    public Field NegativeLimit => new(State?.NegativeLimit);
    public Field PositiveLimit => new(State?.PositiveLimit);
    public Field OriginSensor => new(State is { OriginKnown: true } ? State.Origin : null);
    public Field ProbeState => new(null);
    public Field ActualPosition => new(State?.ActualPosition, PositionUnit);
    public Field ActualVelocity => new(State?.ActualVelocity, SpeedUnit);
    public Field ActualTorque => new(null);
    public Field TargetPosition => new(State?.CommandPosition, PositionUnit);
    public TargetRow[] AbsolutePositions => [_rows[Axis][0]];
    public TargetRow[] RelativePositions => [_rows[Axis][1]];
    public object[] ManualParameters => [];

    public void Update(BenchFeedback feedback)
    {
        _feedback = feedback;
        if (_active is { } row)
        {
            var state = feedback.Axes.FirstOrDefault(item => item.Axis == row.Axis.Configuration.Axis && item.Valid);
            row.RunState = new(state?.Busy);
            row.DoneState = new(state?.Arrived);
        }
        Notify();
    }

    public async Task SetViewVisibleAsync(bool visible)
    {
        _visible = visible;
        ++_selection;
        if (!visible) await ReleaseJogAsync();
        Notify();
    }

    public async Task OperateAsync(string action, int? position = null)
    {
        if (CanOperate && (action != "Home" || SupportsHoming))
            await ExecuteAsync(Axis, action);
    }

    public async Task PressMomentaryAsync(string action)
    {
        if (!CanOperate || _hold is not null) return;
        if (action == "Reset") { await ExecuteAsync(Axis, action); return; }
        if (action is not ("Positive" or "Negative")) return;
        _hold = new CancellationTokenSource();
        await ExecuteAsync(Axis, action, held: _hold.Token);
    }

    public async Task ReleaseJogAsync()
    {
        if (_hold is { } hold)
        {
            _hold = null;
            hold.Cancel();
            hold.Dispose();
        }
        var result = await _session.ReleaseJogAsync();
        if (!string.IsNullOrEmpty(result.Message)) OperationMessage = result.Message;
        Notify();
    }

    public async Task MoveAsync(object row)
    {
        if (!CanOperate || row is not TargetRow target || target != CurrentRow) return;
        var result = await ExecuteAsync(Axis, target.RunState.BooleanValue == true ? "Stop" :
            target.Relative ? "Relative" : "Absolute", target.Target);
        if (result.Accepted) _active = target;
    }

    public ParameterEntry? BeginEntry(object field)
    {
        if (!CanOperate || State?.Busy != false || !ReferenceEquals(field, CurrentRow.Position)) return null;
        var row = CurrentRow;
        var selection = _selection;
        static string? Validate(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && double.IsFinite(number) ? null : "请输入有效的有限数值。";
        return new(row.Name, PositionUnit, row.Position.Value, false, Validate, text =>
        {
            if (selection == _selection && CanOperate && State?.Busy == false && Validate(text) is null)
                row.SetTarget(double.Parse(text, CultureInfo.InvariantCulture));
            Notify();
            return Task.CompletedTask;
        });
    }

    private async Task<BenchResult> ExecuteAsync(AxisId axis, string action, double target = 0, CancellationToken held = default)
    {
        var result = await _session.AxisCommandAsync(axis, action, target, held);
        OperationMessage = result.Message;
        Update(await _session.ReadAsync());
        return result;
    }

    private void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    public sealed record DeviceOption(string Name);
    public sealed record AxisOption(AxisConfiguration Configuration)
    {
        public string Name => $"{Configuration.Name} · {Configuration.Axis}";
    }
    public sealed class Field(object? content, string unit = "")
    {
        public string Value => content is double n ? n.ToString("0.###", CultureInfo.InvariantCulture) : content?.ToString() ?? "—";
        public string Unit { get; } = unit;
        public bool? BooleanValue => content as bool?;
        public bool? DisplayBooleanValue => BooleanValue;
        public string State => content is null ? "无有效反馈" : "运动卡反馈";
        public EditText Edit => new(Value);
    }
    public sealed record EditText(string Draft) { public string Result => ""; }
    public sealed class TargetRow(AxisOption axis, bool relative)
    {
        public AxisOption Axis { get; } = axis;
        public bool Relative { get; } = relative;
        public int Index => 0;
        public string Name => Relative ? "相对定位测试点" : "绝对定位测试点";
        public double Target { get; private set; }
        public Field Position { get; private set; } = new(0d, "mm");
        public Field Speed { get; } = new(axis.Configuration.PositioningVelocity, "mm/s");
        public Field Acceleration { get; } = new(axis.Configuration.PositioningAcceleration, "mm/s²");
        public Field Deceleration { get; } = new(axis.Configuration.PositioningDeceleration, "mm/s²");
        public Field? Dwell => null;
        public Field RunState { get; internal set; } = new(null);
        public Field DoneState { get; internal set; } = new(null);
        internal void SetTarget(double number)
        {
            Target = number;
            Position = new(number, "mm");
        }
    }
}
