using Company.Hardware.ControlCard;

namespace Company.FlyScan.Device;

/// <summary>FlyScan 的设备调用入口。会话和反馈只通过运动控制器契约访问。</summary>
public sealed class FlyScanDeviceService : IDisposable
{
    private readonly IMotionController _controller;

    public FlyScanDeviceService(IMotionController controller, MotionConfiguration configuration)
    {
        _controller = controller;
        if (!_controller.Initialize(configuration))
        {
            _controller.Close();
            throw new InvalidOperationException("无法初始化飞拍控制卡会话。");
        }
    }

    public bool IsInitialized => _controller.IsInitialized;
    public IReadOnlyList<AxisState> AxisStates => _controller.AxisStates;

    public AxisState? ReadAxis(AxisId axis) => _controller.RefreshAxisState(axis)
        ? AxisStates.FirstOrDefault(state => state.Axis == axis && state.Valid)
        : null;

    public bool RefreshAxes() => _controller.RefreshAxisState(null);

    public bool OperateAxis(AxisState feedback, string action, double position, out string message)
    {
        var axis = feedback.Axis;
        switch (action)
        {
            case "Enable": return SetAxisEnabled(axis, !feedback.Enable, out message);
            case "Home": return _controller.HomeAxis(axis, out message);
            case "Reset": return _controller.ResetAxisFault(axis, out message);
            case "Stop": return Stop(axis, StopMode.Decelerate, out message);
            case "Absolute": return _controller.MoveAbsolute(axis, position, out message);
            case "Relative": return _controller.MoveRelative(axis, position, out message);
            case "Positive": return _controller.JogAxis(axis, JogDirection.Positive, out message);
            case "Negative": return _controller.JogAxis(axis, JogDirection.Negative, out message);
            default:
                message = "未知轴操作。";
                return false;
        }
    }

    public bool SetAxisEnabled(AxisId axis, bool enabled, out string message) =>
        _controller.SetAxisEnabled(axis, enabled, out message);

    public bool Stop(AxisId? axis, StopMode mode, out string message) =>
        _controller.TryStop(axis, mode, out message);

    public bool MoveLinearPath(CoordinateId coordinate, List<Position3D> points, out string message) =>
        _controller.MoveLinearPath(coordinate, points, out message);

    public CoordinateState ReadCoordinate(CoordinateId coordinate) =>
        _controller.CoordinateStates.Single(state => state.CoordinateId == coordinate);

    public bool ClearTrajectory(CoordinateId coordinate) =>
        _controller.CancelTrajectory(coordinate, out _) &&
        ReadCoordinate(coordinate) is { Valid: true, Cleared: true, Busy: false, Queued: false, Enabled: false };

    public IReadOnlyDictionary<int, DigitalPointState>? ReadDigitalBank(uint bank, bool input) =>
        ReadDigitalPoints(input)?.Where(point => point.Bank == bank).ToDictionary(point => point.Bit);

    internal IReadOnlyList<DigitalPointState>? ReadDigitalPoints(bool input) => input
        ? (_controller.RefreshInputs(out _) ? _controller.InputStates : null)
        : (_controller.RefreshOutputs(out _) ? _controller.OutputStates : null);

    public bool WriteOutput(uint bank, int bit, bool value, out string message) =>
        _controller.WriteOutput(new DigitalPointState(bank, bit), value, out message);

    public CylinderFunctionBlock CreateCylinder(CylinderIo io, CylinderSettings settings, TimeProvider clock) =>
        new(this, io, settings, clock);

    public void Dispose() => _controller.Close();
}
