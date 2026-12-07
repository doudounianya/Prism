using Company.FlyScan.Device;

namespace Company.FlyScan.Runtime;

public sealed partial class SimulatedMachine
{
    // 飞拍仿真的专用组，避开扫描握手和通用 IO。实机映射由对应机型提供。
    private const uint CylinderBank = 2;
    private static readonly CylinderIo CylinderMapping = new(CylinderBank, 0, 1, 0, 1);
    private static readonly TimeProvider CylinderClock = TimeProvider.System;
    private static readonly TimeSpan PhysicalTravel = TimeSpan.FromMilliseconds(160);
    private readonly CylinderFunctionBlock _cylinder;
    private readonly string? _cylinderSettingsPath;
    private bool _simulateCylinderSensors = true;
    private CylinderDirection? _physicalPosition = CylinderDirection.Retract;
    private CylinderDirection? _plantCommand;
    private long _plantStarted;
    private (bool Retract, bool Extend)? _injectedSensors;

    public CylinderFeedback Cylinder => _cylinder.Feedback;
    public CylinderSettings CylinderConfiguration => _cylinder.Settings;
    internal string? CylinderSettingsMessage { get; private set; }
    public event EventHandler? CylinderChanged;

    /// <summary>控制仿真缸的物理 DI 是否响应。它与功能块的虚拟传感器选项独立。</summary>
    public void SetSimulatedCylinderSensors(bool enabled)
    {
        _simulateCylinderSensors = enabled;
        TickCylinder();
    }

    public void TickCylinder()
    {
        if (_disposed) return;
        var previous = Cylinder;
        if (CardConnected) SimulateCylinderInputs();
        else
        {
            if (_plantCommand is not null) _physicalPosition = null;
            _plantCommand = null;
            _injectedSensors = null;
        }
        _cylinder.Tick(CardConnected, CanAdjust);
        if (previous != Cylinder) CylinderChanged?.Invoke(this, EventArgs.Empty);
    }

    internal bool TryOperateCylinder(string action, out string message)
    {
        if (!CanAdjust)
        {
            message = "需手动调试、有效反馈和对应角色。";
            return false;
        }

        TickCylinder();
        bool accepted = action switch
        {
            "Retract" => _cylinder.TryStart(CylinderDirection.Retract),
            "Extend" => _cylinder.TryStart(CylinderDirection.Extend),
            "Reset" => _cylinder.TryReset(),
            _ => false
        };
        message = accepted ? (action == "Reset" ? "气缸报警已复位。" : "气缸请求已接受，等待到位反馈。")
            : "气缸请求未执行，请检查动作状态、反馈及报警。";
        CylinderChanged?.Invoke(this, EventArgs.Empty);
        return accepted;
    }

    internal string ConfigureCylinder(CylinderSettings settings)
    {
        if (!CanAdjust) return "需手动调试、有效反馈和对应角色。";
        TickCylinder();
        if (!_cylinder.CanConfigure(settings)) return "操作条件已变化，请重新打开参数设置。";
        if (_cylinderSettingsPath is { } path && !SimulatedCylinderSettings.TrySave(path, settings, out string? error))
            return "仿真气缸参数保存失败，当前参数未更新。" + error;

        // 保存与应用在同一个仿真调度线程内完成。
        _cylinder.TryConfigure(settings);
        CylinderSettingsMessage = null;
        CylinderChanged?.Invoke(this, EventArgs.Empty);
        return _cylinderSettingsPath is null ? "仿真气缸参数已更新。" : "仿真气缸参数已保存。";
    }

    private void SimulateCylinderInputs()
    {
        CylinderDirection? command = Cylinder switch
        {
            { RetractOutput: true, ExtendOutput: false } => CylinderDirection.Retract,
            { RetractOutput: false, ExtendOutput: true } => CylinderDirection.Extend,
            _ => null
        };
        if (command != _plantCommand)
        {
            _plantCommand = command;
            _plantStarted = CylinderClock.GetTimestamp();
            if (command is not null && command != _physicalPosition) _physicalPosition = null;
        }
        if (_simulateCylinderSensors && command is not null && CylinderClock.GetElapsedTime(_plantStarted) >= PhysicalTravel)
            _physicalPosition = command;

        var next = (_simulateCylinderSensors && _physicalPosition == CylinderDirection.Retract,
            _simulateCylinderSensors && _physicalPosition == CylinderDirection.Extend);
        if (_injectedSensors == next) return;
        if (_simulation.SetInput(CylinderBank, CylinderMapping.RetractInput, next.Item1) &&
            _simulation.SetInput(CylinderBank, CylinderMapping.ExtendInput, next.Item2)) _injectedSensors = next;
    }
}
