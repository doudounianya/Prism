using Company.Hmi.Contracts;
/*
 * 文件职责与维护说明：
 * 气缸参数页专用显示组织：从现有缩回/伸出字段组成方向行，并根据命令、完成、报警反馈归纳显示状态。
 * 状态仅供界面说明，不替代 PLC 的动作与安全逻辑。
 */
using Company.PlcHmi.Main.Models;
using Company.PlcHmi.Main.Services.PLC;
using Company.PlcHmi.Shared.PLC.Runtime;
using ReactiveUI;
using System.ComponentModel;
using System.Globalization;

namespace Company.PlcHmi.Main.ViewModels;

public sealed class CylinderParameterViewModel(ComponentBindingCatalog catalog, ComponentPageSession session, IPlcRuntime runtime, ComponentOperationSession operations, ModeControlViewModel? modeControl = null)
    : ComponentParameterViewModel("气缸", catalog, session, runtime, operations, modeControl), ICylinderParameterPage
{
    public void SelectComponent(int offset)
    {
        var index = SelectedComponent is { } selected ? Components.ToList().IndexOf(selected) : -1;
        var next = index + offset;
        if (next >= 0 && next < Components.Count) SelectedComponent = Components[next];
    }

    private IReadOnlyList<CylinderDirectionRow> _directions = [];
    private IReadOnlyList<PlcDisplayField> _observed = [];
    public IReadOnlyList<CylinderDirectionRow> Directions { get => _directions; private set => this.RaiseAndSetIfChanged(ref _directions, value); }
    public CylinderDirectionRow? Retract => Directions.FirstOrDefault(d => d.Direction == "缩回");
    public CylinderDirectionRow? Extend => Directions.FirstOrDefault(d => d.Direction == "伸出");
    public bool HasAlarmFeedback => Directions.Any(d => d.Alarm?.CanRead == true);

    public CylinderPlcFeedback? PlcFeedback { get; private set; }
    public CylinderOptions? Options { get; private set; }
    public bool HasExtendedCylinderFields => PlcFeedback is not null || Options is not null;

    private static bool? Signal(PlcDisplayField? field) => field?.DisplayBooleanValue;
    private static int? CurrentNumber(PlcDisplayField? field) =>
        field?.HasCurrentValue == true && int.TryParse(field.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code)
            ? code : null;

    private int? PlcState => CurrentNumber(PlcFeedback?.StateCode);
    private bool? PlcAlarm => PlcFeedback?.Alarm?.BooleanValue;
    private bool AlarmActive => PlcAlarm == true || PlcState == 5;
    private string? AlarmReason => CurrentNumber(PlcFeedback?.AlarmCode) switch
    {
        1 => "伸出超时",
        2 => "缩回超时",
        3 => "伸出到位丢失",
        4 => "缩回到位丢失",
        5 => "传感器异常",
        _ => null
    };

    public string PlcAlarmText => AlarmActive
        ? (AlarmReason ?? "气缸报警")
        : PlcAlarm == false ? "无报警" : "未知";

    public string SensorSource => Options?.VirtualSensor?.BooleanValue switch
    {
        true => "虚拟传感器 · 定时模拟到位",
        false => "物理传感器",
        _ => "未知"
    };

    public string CurrentState
    {
        get
        {
            // 新版反馈优先展示 PLC 的状态和报警。旧点表继续按伸缩方向反馈归纳。
            if (AlarmActive) return AlarmReason is { } reason ? reason + "报警" : "气缸报警";
            if (PlcFeedback?.StateCode is null)
                return LegacyState;
            string simulated = Options?.VirtualSensor?.BooleanValue == true ? "（模拟）" : "";
            return PlcState switch
            {
                0 => "空闲",
                1 => "伸出中",
                2 => "已伸出" + simulated,
                3 => "缩回中",
                4 => "已缩回" + simulated,
                null => "未知",
                int code => $"未知状态（{code}）"
            };
        }
    }

    private string LegacyState => (Signal(Retract?.Alarm), Signal(Extend?.Alarm), Signal(Retract?.Complete), Signal(Extend?.Complete),
        Signal(Retract?.CommandFeedback), Signal(Extend?.CommandFeedback)) switch
    {
        (true, true, _, _, _, _) => "双向报警",
        (true, _, _, _, _, _) => "缩回报警",
        (_, true, _, _, _, _) => "伸出报警",
        (_, _, true, true, _, _) => "到位信号冲突",
        (_, _, _, _, true, true) => "方向命令冲突",
        (_, _, _, _, true, false) when Signal(Retract?.Complete) != true => "缩回中",
        (_, _, _, _, false, true) when Signal(Extend?.Complete) != true => "伸出中",
        (_, _, true, _, _, _) => "已缩回",
        (_, _, _, true, _, _) => "已伸出",
        (_, _, false, false, false, false) => "未到位",
        _ => "未知"
    };
    public string StateColor => CurrentState switch
    {
        var state when state.Contains("报警") || state.Contains("冲突") => "#D84436",
        var state when state.EndsWith("中") => "#E56C22",
        var state when state.StartsWith("已") => "#159947",
        _ => "#8795A4"
    };

    private static readonly string[] ParameterFields =
    [
        "Parameters.Retract.ArrivalDelay", "Parameters.Retract.AlarmTimeout",
        "Parameters.Extend.ArrivalDelay", "Parameters.Extend.AlarmTimeout",
        "Parameters.SingleAct", "Parameters.VirtualSensor",
        "Parameters.Retract.SimulationTime", "Parameters.Extend.SimulationTime"
    ];
    private static readonly string[] FeedbackSignals =
    [
        "Retract.CommandFeedback", "Retract.Sensor", "Retract.Complete", "Retract.Alarm", "Retract.Output",
        "Extend.CommandFeedback", "Extend.Sensor", "Extend.Complete", "Extend.Alarm", "Extend.Output",
        "Alarm", "AlarmCode", "PlcState", "ActionCount"
    ];
    protected override bool IsHeader(PlcDisplayField f) => f.LogicalId == SelectedComponent?.Id + ".Retract.Elapsed" || f.LogicalId == SelectedComponent?.Id + ".Extend.Elapsed";
    protected override bool IsPersistentFeedback(PlcDisplayField f) => FeedbackSignals.Any(name => f.LogicalId == SelectedComponent?.Id + "." + name);
    protected override IReadOnlyList<PlcDisplayField> BuildDetails() => ParameterFields.Select(s => Fields.FirstOrDefault(f => f.LogicalId == SelectedComponent?.Id + "." + s)).OfType<PlcDisplayField>().ToArray();

    private PlcDisplayField? VisibleField(string suffix) =>
        VisibleFields.FirstOrDefault(f => f.LogicalId == SelectedComponent?.Id + "." + suffix);

    private PlcDisplayField? ConfiguredField(string suffix) => VisibleField(suffix) is { CanRead: true } field ? field : null;

    protected override void BuildRows()
    {
        Directions = new[] { ("缩回", "Retract"), ("伸出", "Extend") }.Select(d => new CylinderDirectionRow(d.Item1,
            VisibleField(d.Item2 + ".CommandFeedback"), VisibleField(d.Item2 + ".Sensor"), VisibleField(d.Item2 + ".Complete"),
            VisibleField(d.Item2 + ".Alarm"), VisibleField(d.Item2 + ".Elapsed"),
            VisibleField("Parameters." + d.Item2 + ".ArrivalDelay"), VisibleField("Parameters." + d.Item2 + ".AlarmTimeout"))).ToArray();
        ObserveDirections();
    }
    private void ObserveDirections()
    {
        foreach (var field in _observed) field.PropertyChanged -= SignalChanged;
        var alarm = ConfiguredField("Alarm");
        var state = ConfiguredField("PlcState");
        var actionCount = ConfiguredField("ActionCount");
        var retractOutput = ConfiguredField("Retract.Output");
        var extendOutput = ConfiguredField("Extend.Output");
        PlcFeedback = new[] { alarm, state, actionCount, retractOutput, extendOutput }.Any(f => f is not null)
            ? new(alarm, ConfiguredField("AlarmCode"), state, retractOutput, extendOutput, actionCount) : null;

        var singleAct = ConfiguredField("Parameters.SingleAct");
        var virtualSensor = ConfiguredField("Parameters.VirtualSensor");
        var retractSimulation = ConfiguredField("Parameters.Retract.SimulationTime");
        var extendSimulation = ConfiguredField("Parameters.Extend.SimulationTime");
        Options = new[] { singleAct, virtualSensor, retractSimulation, extendSimulation }.Any(f => f is not null)
            ? new(singleAct, virtualSensor, retractSimulation, extendSimulation) : null;

        _observed = Directions.SelectMany(d => new[] { d.CommandFeedback, d.Complete, d.Alarm })
            .Concat(new[] { PlcFeedback?.Alarm, PlcFeedback?.AlarmCode, PlcFeedback?.StateCode, Options?.VirtualSensor })
            .OfType<PlcDisplayField>().ToArray();
        foreach (var field in _observed) field.PropertyChanged += SignalChanged;
        this.RaisePropertyChanged(nameof(Retract)); this.RaisePropertyChanged(nameof(Extend));
        this.RaisePropertyChanged(nameof(HasAlarmFeedback));
        this.RaisePropertyChanged(nameof(PlcFeedback));
        this.RaisePropertyChanged(nameof(Options));
        this.RaisePropertyChanged(nameof(HasExtendedCylinderFields));
        NotifyState();
    }
    private void SignalChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlcDisplayField.DisplayBooleanValue) or nameof(PlcDisplayField.State) or nameof(PlcDisplayField.Value))
            NotifyState();
    }
    private void NotifyState()
    {
        this.RaisePropertyChanged(nameof(CurrentState));
        this.RaisePropertyChanged(nameof(StateColor));
        this.RaisePropertyChanged(nameof(PlcAlarmText));
        this.RaisePropertyChanged(nameof(SensorSource));
    }
    protected override object CaptureRows() => Directions;
    protected override void RestoreRows(object? rows) { Directions = (IReadOnlyList<CylinderDirectionRow>)rows!; ObserveDirections(); }
}
