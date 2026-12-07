using Company.Hardware.ControlCard;

namespace Company.MotionBench.Runtime;

public sealed record BenchFeedback(bool Connected, IReadOnlyList<AxisState> Axes, CoordinateState? Coordinate);
public sealed record BenchResult(bool Accepted, string Message);

/// <summary>测试台只通过公共控制器契约读写，串行化按钮、反馈刷新和会话关闭。</summary>
public sealed class MotionBenchSession
{
    private readonly MotionControllerBase _controller;
    private readonly MotionConfiguration _configuration;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _trajectoryRequested;
    private AxisId? _jogging;
    private bool _jogStopRequested;

    public MotionBenchSession(MotionControllerBase controller, MotionConfiguration configuration, bool supportsHoming, bool supportsInterpolation)
    {
        _controller = controller;
        _configuration = configuration.Snapshot();
        _configuration.Validate();
        if (_configuration.Axes.Length != 2 ||
            _configuration.Axes.Any(axis => axis.Unit != MotionAxisUnit.Millimetre || !axis.SoftLimitEnabled) ||
            _configuration.Coordinates is not [{ CoordinateEnabled: true, Axes.Length: 2 } group] ||
            _configuration.Synchronizations.Any(item => item.Enabled))
            throw new ArgumentException("测试台需要两根启用软限位的毫米轴、一组 XY 坐标组，以及独立轴配置。");
        Group = group;
        SupportsHoming = supportsHoming;
        SupportsInterpolation = supportsInterpolation;
    }

    public IReadOnlyList<AxisConfiguration> Axes => _configuration.Axes;
    public CoordinateConfiguration Group { get; }
    public bool SupportsHoming { get; }
    public bool SupportsInterpolation { get; }

    public Task<BenchResult> ConnectAsync() => RunAsync(() => _controller.IsInitialized || _controller.Initialize(_configuration)
        ? new BenchResult(true, "控制卡已连接。")
        : new BenchResult(false, "初始化失败，请查看运行日志和设备配置。"));

    public Task<BenchFeedback> ReadAsync() => RunAsync(Read);

    public Task<BenchResult> AxisCommandAsync(AxisId axis, string command, double target = 0,
        CancellationToken held = default) => RunAsync<BenchResult>(() =>
    {
        if (command == "Stop") return StopAxis(axis);
        if (held.IsCancellationRequested || !_controller.IsInitialized || !_controller.RefreshAxisState(axis) ||
            _controller.AxisStates.SingleOrDefault(item => item.Axis == axis) is not { Valid: true, Mapped: true } state)
            return new(false, "轴反馈无效或请求已释放。");
        if (_trajectoryRequested || _jogging.HasValue)
            return new(false, "插补任务或点动仍在占用，请先确认停止。");
        string message = "当前轴操作不可用。";
        bool accepted;
        switch (command)
        {
            case "Enable": accepted = _controller.SetAxisEnabled(axis, !state.Enable, out message); break;
            case "Home" when SupportsHoming: accepted = _controller.HomeAxis(axis, out message); break;
            case "Reset": accepted = _controller.ResetAxisFault(axis, out message); break;
            case "Absolute": accepted = _controller.MoveAbsolute(axis, target, out message); break;
            case "Relative": accepted = _controller.MoveRelative(axis, target, out message); break;
            case "Positive" or "Negative" when held.CanBeCanceled:
                _jogging = axis;
                _jogStopRequested = false;
                accepted = _controller.JogAxis(axis, command == "Positive" ? JogDirection.Positive : JogDirection.Negative, out message);
                if (!accepted || held.IsCancellationRequested)
                {
                    var stop = StopAxis(axis);
                    if (!stop.Accepted) message += " " + stop.Message;
                    return new(false, message);
                }
                break;
            default: accepted = false; break;
        }
        return new(accepted, message);
    });

    public Task<BenchResult> ReleaseJogAsync() => RunAsync(() => _jogging is { } axis
        ? StopAxis(axis) : new BenchResult(true, ""));

    public Task<BenchResult> StartLineAsync(double x, double y) => RunAsync<BenchResult>(() =>
    {
        if (!SupportsInterpolation || !_controller.IsInitialized || _trajectoryRequested || _jogging.HasValue)
            return new(false, "插补未就绪或仍有任务，请检查连接并确认停止。");
        if (!_controller.RefreshAxisState(null) || _controller.AxisStates.Any(axis =>
                !axis.Valid || !axis.Enable || !axis.Homed || axis.Alarm || axis.EmergencyStop || axis.Busy || axis.Paused))
            return new(false, "XY 插补需要两轴已回零、使能、停稳且反馈正常。");
        var geometry = new[] { x, y };
        for (int i = 0; i < geometry.Length; i++)
        {
            var axis = Axes.Single(item => item.Axis == Group.Axes[i]);
            if (!double.IsFinite(geometry[i]) || geometry[i] < axis.SoftLimitNegative || geometry[i] > axis.SoftLimitPositive)
                return new(false, "插补终点必须为软限位内的有限数值。");
        }
        _trajectoryRequested = true;
        bool accepted = _controller.MoveLinearPath(Group.CoordinateId, [new() { X = x, Y = y }], out var message);
        if (!accepted && _controller.RefreshCoordinateState(Group.CoordinateId) &&
            _controller.CoordinateStates.Single() is { Valid: true, Exist: false })
            _trajectoryRequested = false;
        return new(accepted, message);
    });

    public Task<BenchResult> CancelAsync() => RunAsync(Cancel);
    public Task<BenchResult> StopAllAsync() => RunAsync(() => StopAxis(null));

    public Task<BenchResult> DisconnectAsync() => RunAsync<BenchResult>(() =>
    {
        if (_controller.IsInitialized)
        {
            var stopped = StopAxis(null);
            if (!stopped.Accepted) return stopped;
            var feedback = Read();
            if (_trajectoryRequested || _jogging.HasValue ||
                feedback.Axes.Any(axis => !axis.Valid || axis.Busy || axis.Paused || axis.Homing))
                return new(false, "停止尚未确认，连接保持打开。");
        }
        if (!_controller.TryClose()) return new(false, "控制卡资源尚未释放，请重试关闭。");
        _trajectoryRequested = false;
        _jogging = null;
        return new(true, "会话已关闭。");
    });

    private BenchResult StopAxis(AxisId? axis)
    {
        if (!_controller.IsInitialized) return new(true, "");
        bool stopped = _controller.TryStop(axis, StopMode.Decelerate, out var message);
        if (stopped && _jogging.HasValue && (axis is null || axis == _jogging)) _jogStopRequested = true;
        Read();
        return new(stopped, message);
    }

    private BenchResult Cancel()
    {
        if (!_trajectoryRequested) return new(true, "没有待停止的插补任务。");
        bool accepted = _controller.CancelTrajectory(Group.CoordinateId, out var message);
        Read();
        return new(accepted, message);
    }

    private BenchFeedback Read()
    {
        if (!_controller.IsInitialized) return new(false, [], null);
        _controller.RefreshAxisState(null);
        _controller.RefreshCoordinateState(Group.CoordinateId);
        var axes = _controller.AxisStates;
        var coordinate = _controller.CoordinateStates.Single();
        if (coordinate is { Valid: true, Busy: false, Queued: false, Enabled: false, Paused: false } &&
            (coordinate.Cleared || coordinate.Arrived || !coordinate.Exist))
            _trajectoryRequested = false;
        if (_jogStopRequested && _jogging is { } jogging && axes.Any(item =>
                item.Axis == jogging && item is { Valid: true, Busy: false, Paused: false }))
            _jogging = null;
        return new(true, axes, coordinate);
    }

    private async Task<T> RunAsync<T>(Func<T> action)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(action).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }
}
