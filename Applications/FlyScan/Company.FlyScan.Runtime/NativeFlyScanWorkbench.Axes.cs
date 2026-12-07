using Company.FlyScan.Device;
using Company.Hardware.ControlCard;

namespace Company.FlyScan.Runtime;

public sealed partial class NativeFlyScanWorkbench
{
    private readonly Dictionary<AxisId, AxisActivity> _axisActivity = [];
    private volatile WorkbenchFeedback _workbench = new([], null, null);

    public bool AxisAndIoEnabled { get; }
    public string AxisDeviceName => "汇川 IMC30G-E";
    public bool IsAxisSimulation => false;
    public bool SupportsHoming { get; }
    public IReadOnlyList<AxisConfiguration> Axes { get; }
    public uint InputBankCount { get; }
    public uint OutputBankCount { get; }
    public IReadOnlyList<DigitalPointState>? GetIo(bool input) => input ? _workbench.Inputs : _workbench.Outputs;
    public AxisState? ReadAxis(AxisId axis) => _workbench.Axes.FirstOrDefault(state => state.Axis == axis && state.Valid);
    public bool IsFollower(AxisId axis) => false; // 当前汇川驱动拒绝启用包含电子齿轮关系的运动配置。

    public Task<(bool Accepted, string Message)> OperateAxisAsync(AxisId axis, string action, double position,
        long contextVersion, CancellationToken hold = default) => Task.Run(() =>
    {
        lock (_gate)
        {
            if (!AxisAndIoEnabled || _closed || _closing || !Axes.Any(item => item.Axis == axis))
                return (false, "当前轴未配置实机调试。");

            // 停止当前会话已经发出的动作时，即使许可撤销也可以请求停机。
            if (action == "Stop" && _axisActivity.ContainsKey(axis))
                return RequestAxisStop(axis);
            if (!Refresh() || ContextVersion != contextVersion || hold.IsCancellationRequested ||
                ReadAxis(axis) is not { Mapped: true, EmergencyStop: false })
                return (false, "需现场手动调试许可、有效轴反馈和 Windows 操作权限。");
            if (action == "Stop") return RequestAxisStop(axis);
            if (_axisActivity.ContainsKey(axis))
                return (false, "轴动作或停止仍待确认。");
            if (action is not ("Enable" or "Home" or "Positive" or "Negative") ||
                (action == "Home" && !SupportsHoming))
                return (false, "当前实机配置未开放此轴操作。");
            if ((action is "Positive" or "Negative") && !hold.CanBeCanceled)
                return (false, "点动必须持续按住按钮。");
            // 轮询气缸和多个轴后，再核对实际许可，避免使用上一次读取放行运动。
            if (hold.IsCancellationRequested || _session.ReadInput(_permission.Point) != _permission.ActiveLevel || !_authorized())
            {
                Refresh();
                return (false, "手动调试许可已变化。");
            }

            bool accepted = _session.TryOperateAxis(axis, action, out string message);
            if (action is "Home" or "Positive" or "Negative")
            {
                if (accepted) _axisActivity[axis] = new(action, hold);
                if (!accepted || hold.IsCancellationRequested) RequestAxisStop(axis);
            }
            return (accepted, message);
        }
    });

    public Task ReleaseAxisJogAsync() => Task.Run(() =>
    {
        lock (_gate)
        {
            foreach (var (axis, state) in _axisActivity.ToArray())
                if (state.Command is ("Positive" or "Negative") && state.Hold.IsCancellationRequested) RequestAxisStop(axis);
        }
    });

    private (bool Accepted, string Message) RequestAxisStop(AxisId axis)
    {
        bool accepted = _session.TryStopAxis(axis, out string message);
        _axisActivity[axis] = new("Stop", default, accepted, Environment.TickCount64 + 250);
        return (accepted, message);
    }

    private void RefreshAxisAndIo(IReadOnlyList<DigitalPointState>? inputs, bool allowed)
    {
        var outputs = _session.ReadIo(input: false);
        var axes = _session.ReadAxes();
        foreach (var (axis, activity) in _axisActivity.ToArray())
        {
            var feedback = axes.FirstOrDefault(state => state.Axis == axis && state.Valid);
            if (activity.Command == "Stop")
            {
                if (activity.StopAccepted && inputs is not null && feedback is { Busy: false, Homing: false, Mapped: true })
                    _axisActivity.Remove(axis);
                else if (Environment.TickCount64 >= activity.RetryAfter)
                    RequestAxisStop(axis);
            }
            else if (!allowed || activity.Hold.IsCancellationRequested || feedback is not { Alarm: false, EmergencyStop: false, Mapped: true } ||
                     (activity.Command == "Positive" && feedback.PositiveLimit) ||
                     (activity.Command == "Negative" && feedback.NegativeLimit))
                RequestAxisStop(axis);
            else if (activity.Command == "Home" && !feedback.Homing && !feedback.Busy)
                _axisActivity.Remove(axis);
        }
        _workbench = new(inputs is null ? [] : axes, inputs, outputs);
    }

    private static bool? FindInput(IReadOnlyList<DigitalPointState>? inputs, CylinderIoPoint point) =>
        inputs?.FirstOrDefault(state => state.Bank == point.Bank && state.Bit == point.Bit) is { Valid: true, Available: true } match
            ? match.Value : null;

    private sealed record AxisActivity(string Command, CancellationToken Hold, bool StopAccepted = false, long RetryAfter = 0);
    private sealed record WorkbenchFeedback(IReadOnlyList<AxisState> Axes,
        IReadOnlyList<DigitalPointState>? Inputs, IReadOnlyList<DigitalPointState>? Outputs);
}
