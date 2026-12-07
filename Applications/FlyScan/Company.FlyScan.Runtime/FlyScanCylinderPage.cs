using Company.FlyScan.Device;
using Company.Hmi.Contracts;
using System.ComponentModel;
using System.Globalization;

namespace Company.FlyScan.Runtime;

/// <summary>把飞拍设备的气缸状态适配到公共参数页。权限与提交上下文属于应用。</summary>
public sealed class FlyScanCylinderPage : ICylinderParameterPage, INotifyPropertyChanged, IDisposable
{
    private readonly ICylinderPageSource _machine;
    private bool _visible;
    private int _viewRevision;
    private string _message = "";
    private CylinderDefinition? _selected;
    private static readonly CylinderFeedback Unmapped = new(null, null, null, null, null, null, CylinderAlarm.None, 0, 0, 0);

    public FlyScanCylinderPage(ICylinderPageSource machine)
    {
        _machine = machine;
        Devices = [machine.DeviceName];
        _selected = machine.Cylinders.FirstOrDefault();
        machine.CylinderChanged += CylinderChanged;
        machine.PropertyChanged += MachineChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public IReadOnlyList<string> Devices { get; }
    public string SelectedDevice { get => Devices[0]; set { } }
    public IReadOnlyList<CylinderDefinition> Components => _machine.Cylinders;
    public CylinderDefinition? SelectedComponent
    {
        get => _selected;
        set
        {
            if (_selected == value || value is null || !Components.Contains(value)) return;
            _selected = value;
            _message = "";
            _viewRevision++;
            Changed();
        }
    }

    public bool SimulateSensors
    {
        get => _selected is { } cylinder && _machine.CylinderSensorsEnabled(cylinder.Number);
        set
        {
            if (_selected is { } cylinder) _machine.SetSimulatedCylinderSensors(cylinder.Number, value);
        }
    }

    private CylinderFeedback Feedback => _selected is { } cylinder ? _machine.ReadCylinder(cylinder.Number) : Unmapped;
    private CylinderSettings Settings => _selected is { } cylinder
        ? _machine.ReadCylinderSettings(cylinder.Number) : CylinderSettingsFile.Defaults;
    public bool CanUseControls => _selected is not null && _visible && _machine.CanAdjust && Feedback.Ready;
    private bool CanEdit => CanUseControls && Feedback.Command is null && Feedback.Alarm == CylinderAlarm.None;
    public bool HasAlarmFeedback => _selected is not null;
    public bool HasExtendedCylinderFields => HasAlarmFeedback;
    public bool IsSimulation => _machine.IsSimulation;
    public string SensorSource => !IsSimulation ? "汇川 EtherCAT · 实际 DI" :
        Settings.VirtualSensor ? "虚拟传感器 · 上位机定时模拟" : "仿真到位输入 · DI";
    public string OperationMessage => _selected is not { } cylinder ? "尚未配置气缸 IO 点位。" :
        CanUseControls && _message.Length != 0 ? _message :
        _machine.CylinderSettingsMessage(cylinder.Number) ?? (IsSimulation
            ? "可查看气缸反馈。手动调试并具有操作权限时可控制气缸和修改参数。"
            : "可查看汇川反馈。气缸操作和参数修改需要现场手动调试许可及受权的 Windows 账号。");

    public string CurrentState => _selected is null ? "待配置" : Feedback switch
    {
        { Ready: false } => "反馈未知",
        { Alarm: not CylinderAlarm.None } => PlcAlarmText,
        { Command: CylinderDirection.Extend } => "伸出中",
        { Command: CylinderDirection.Retract } => "缩回中",
        { Reached: CylinderDirection.Extend } => Settings.VirtualSensor ? "已伸出（模拟）" : "已伸出",
        { Reached: CylinderDirection.Retract } => Settings.VirtualSensor ? "已缩回（模拟）" : "已缩回",
        { ExtendInput: true } when !Settings.VirtualSensor => "已伸出",
        { RetractInput: true } when !Settings.VirtualSensor => "已缩回",
        _ => "未到位"
    };

    public string StateColor => Feedback.Alarm != CylinderAlarm.None ? "#D84436" :
        Feedback.Command is not null ? "#E56C22" :
        CurrentState.StartsWith("已", StringComparison.Ordinal) ? "#159947" : "#8795A4";

    public string PlcAlarmText => Feedback.Alarm switch
    {
        CylinderAlarm.ExtendTimeout => "伸出超时报警",
        CylinderAlarm.RetractTimeout => "缩回超时报警",
        CylinderAlarm.ConflictingInputs => "到位输入冲突报警",
        CylinderAlarm.FeedbackLost => "气缸反馈中断报警",
        CylinderAlarm.OutputFault => "线圈输出异常报警",
        _ => Feedback.Ready ? "无报警" : "未知"
    };

    public DirectionRow Retract => Direction(CylinderDirection.Retract);
    public DirectionRow Extend => Direction(CylinderDirection.Extend);
    public IReadOnlyList<DirectionRow> Directions => _selected is null ? [] : [Retract, Extend];

    // 共用视图沿用既有字段名。此处提供的是上位机设备服务反馈。
    public DeviceFeedback PlcFeedback => new(
        new(Feedback.Ready ? StateCode().ToString(CultureInfo.InvariantCulture) : "—"),
        new(((int)Feedback.Alarm).ToString(CultureInfo.InvariantCulture)),
        Number(Feedback.ActionCount, ""),
        new(Feedback.RetractOutput), new(Feedback.ExtendOutput));

    public ConfigurationFields Options => new(
        new(null, "双作用气缸", "", "False", false, false),
        new(IsSimulation ? EditKey.VirtualSensor : null, "虚拟传感器", "", Settings.VirtualSensor.ToString(), Settings.VirtualSensor, IsSimulation && CanEdit),
        Editable(EditKey.RetractSimulation, "模拟缩回时间", Settings.Retract.SimulationTime, IsSimulation),
        Editable(EditKey.ExtendSimulation, "模拟伸出时间", Settings.Extend.SimulationTime, IsSimulation));

    public void SelectComponent(int offset)
    {
        if (_selected is null) return;
        var next = Components.ToList().IndexOf(_selected) + offset;
        if (next >= 0 && next < Components.Count) SelectedComponent = Components[next];
    }

    public Task SetViewVisibleAsync(bool visible)
    {
        if (_visible == visible) return Task.CompletedTask;
        _visible = visible;
        _viewRevision++;
        Changed();
        return Task.CompletedTask;
    }

    public async Task OperateAsync(string action, int? position = null)
    {
        if (!CanUseControls || _selected is not { } cylinder) return;
        var revision = _viewRevision;
        var message = await _machine.OperateCylinderAsync(cylinder.Number, action, _machine.ContextVersion);
        if (revision == _viewRevision) _message = message;
        Changed();
    }

    public ParameterEntry? BeginEntry(object field)
    {
        if (!CanEdit || _selected is not { } cylinder || field is not ValueField { Key: { } key, CanEdit: true } value) return null;
        var config = Settings;
        var context = _machine.ContextVersion;
        var view = _viewRevision;
        return new ParameterEntry(value.Name, value.Unit, value.Value, false, Validate, async input =>
        {
            if (CanEdit && view == _viewRevision && context == _machine.ContextVersion && config == Settings &&
                ApplyValue(config, key, input) is { } next)
            {
                var message = await _machine.ConfigureCylinderAsync(cylinder.Number, next, context);
                if (view == _viewRevision) _message = message;
            }
            else _message = "操作条件或参数已变化，请重新打开参数设置。";
            Changed();
        }) { IsBoolean = key == EditKey.VirtualSensor };

        string? Validate(string input) => ApplyValue(config, key, input)?.IsValid() == true
                ? null : "请输入有效值。报警延时须大于到位延时，时间范围为 0～60000 ms，模拟时间至少 1 ms。";
    }

    private static CylinderSettings? ApplyValue(CylinderSettings config, EditKey key, string input)
    {
        if (key == EditKey.VirtualSensor)
            return bool.TryParse(input, out bool enabled) ? config with { VirtualSensor = enabled } : null;
        if (!int.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms) || ms is < 0 or > 60_000)
            return null;
        return key switch
        {
            EditKey.RetractArrival => config with { Retract = config.Retract with { ArrivalDelay = ms } },
            EditKey.ExtendArrival => config with { Extend = config.Extend with { ArrivalDelay = ms } },
            EditKey.RetractTimeout => config with { Retract = config.Retract with { Timeout = ms } },
            EditKey.ExtendTimeout => config with { Extend = config.Extend with { Timeout = ms } },
            EditKey.RetractSimulation when ms > 0 => config with { Retract = config.Retract with { SimulationTime = ms } },
            EditKey.ExtendSimulation when ms > 0 => config with { Extend = config.Extend with { SimulationTime = ms } },
            _ => null
        };
    }

    private DirectionRow Direction(CylinderDirection direction)
    {
        bool retract = direction == CylinderDirection.Retract;
        var timing = Settings.For(direction);
        var name = retract ? "缩回" : "伸出";
        bool? Known(bool value) => Feedback.Ready ? value : null;
        bool alarm = Feedback.Alarm switch
        {
            CylinderAlarm.None => false,
            CylinderAlarm.RetractTimeout => retract,
            CylinderAlarm.ExtendTimeout => !retract,
            _ => true
        };
        return new DirectionRow(name, new(Known(Feedback.Command == direction)),
            new(retract ? Feedback.RetractInput : Feedback.ExtendInput), new(Known(Feedback.Reached == direction)),
            new(alarm ? true : Known(false)), Number(retract ? Feedback.RetractElapsed : Feedback.ExtendElapsed),
            Editable(retract ? EditKey.RetractArrival : EditKey.ExtendArrival, name + "到位延时", timing.ArrivalDelay),
            Editable(retract ? EditKey.RetractTimeout : EditKey.ExtendTimeout, name + "报警延时", timing.Timeout));
    }

    private int StateCode() => Feedback.Alarm != CylinderAlarm.None ? 5 : Feedback.Command switch
    {
        CylinderDirection.Extend => 1,
        CylinderDirection.Retract => 3,
        _ when Feedback.Reached == CylinderDirection.Extend || (!Settings.VirtualSensor && Feedback.ExtendInput == true) => 2,
        _ when Feedback.Reached == CylinderDirection.Retract || (!Settings.VirtualSensor && Feedback.RetractInput == true) => 4,
        _ => 0
    };

    private ValueField Editable(EditKey key, string name, int value, bool supported = true) =>
        new(supported ? key : null, name, "ms", supported ? value.ToString(CultureInfo.InvariantCulture) : "—", null, supported && CanEdit);
    private static ValueField Number(int value, string unit = "ms") =>
        new(null, "", unit, value.ToString(CultureInfo.InvariantCulture), null, false);
    private void CylinderChanged(object? sender, EventArgs e) => Changed();
    private void MachineChanged(object? sender, PropertyChangedEventArgs e) => Changed();
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    public void Dispose()
    {
        _machine.CylinderChanged -= CylinderChanged;
        _machine.PropertyChanged -= MachineChanged;
    }

    public enum EditKey { RetractArrival, ExtendArrival, RetractTimeout, ExtendTimeout,
        RetractSimulation, ExtendSimulation, VirtualSensor }
    public sealed record Signal(bool? DisplayBooleanValue)
    {
        public string State => DisplayBooleanValue switch { true => "有效 · ON", false => "有效 · OFF", _ => "未知" };
    }
    public sealed record FieldEdit(string Draft, bool CanEdit)
    {
        public string Result => CanEdit ? "点击修改参数" : "只读";
    }
    public sealed record ValueField(EditKey? Key, string Name, string Unit, string Value, bool? DisplayBooleanValue, bool CanEdit)
    {
        public FieldEdit Edit => new(Value, CanEdit);
        public string State => CanEdit ? "可修改" : "只读";
    }
    public sealed record DisplayNumber(string Value);
    public sealed record DirectionRow(string Direction, Signal CommandFeedback, Signal Sensor, Signal Complete,
        Signal Alarm, ValueField Elapsed, ValueField ArrivalDelay, ValueField AlarmDelay);
    public sealed record DeviceFeedback(DisplayNumber StateCode, DisplayNumber AlarmCode, ValueField ActionCount,
        Signal RetractOutput, Signal ExtendOutput);
    public sealed record ConfigurationFields(ValueField SingleAct, ValueField VirtualSensor,
        ValueField RetractSimulationTime, ValueField ExtendSimulationTime);
}
