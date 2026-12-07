using Company.FlyScan.Device;

namespace Company.FlyScan.Runtime;

public sealed partial class SimulatedMachine : ICylinderPageSource
{
    private static readonly TimeProvider CylinderClock = TimeProvider.System;
    private static readonly TimeSpan PhysicalTravel = TimeSpan.FromMilliseconds(160);
    private readonly Dictionary<int, CylinderInstance> _cylinders;

    public IReadOnlyList<CylinderDefinition> Cylinders { get; }
    public CylinderFeedback ReadCylinder(int number) => _cylinders[number].Block.Feedback;
    public CylinderSettings ReadCylinderSettings(int number) => _cylinders[number].Block.Settings;
    public bool CylinderSensorsEnabled(int number) => _cylinders[number].SimulateSensors;
    internal string? CylinderSettingsMessage(int number) => _cylinders[number].SettingsMessage;
    public int CylinderAlarmFlags => _cylinders.Values.Aggregate(0, (flags, cylinder) =>
        cylinder.Block.Feedback.Alarm == CylinderAlarm.None ? flags : flags | FlyScanHistory.CylinderAlarmBit(cylinder.Definition.Number));
    public event EventHandler? CylinderChanged;

    string ICylinderPageSource.DeviceName => "IMC30G-E 仿真";
    bool ICylinderPageSource.IsSimulation => true;
    string? ICylinderPageSource.CylinderSettingsMessage(int number) => CylinderSettingsMessage(number);
    Task<string> ICylinderPageSource.OperateCylinderAsync(int number, string action, long contextVersion)
    {
        if (contextVersion != ContextVersion) return Task.FromResult("操作条件已变化，请重新操作。");
        TryOperateCylinder(number, action, out string message);
        return Task.FromResult(message);
    }

    Task<string> ICylinderPageSource.ConfigureCylinderAsync(int number, CylinderSettings settings, long contextVersion) =>
        Task.FromResult(contextVersion == ContextVersion
            ? ConfigureCylinder(number, settings) : "操作条件已变化，请重新打开参数设置。");

    private CylinderInstance CreateCylinder(CylinderDefinition definition, string? firstSettingsPath)
    {
        var path = CylinderSettingsFile.PathFor(firstSettingsPath, definition.Number);
        var settings = CylinderSettingsFile.Load(path, out var message);
        return new(definition, _device.CreateCylinder(definition.Io, settings, CylinderClock), path, message);
    }

    /// <summary>为指定的仿真气缸启用或禁用原始 DI 响应，独立于虚拟传感器。</summary>
    public void SetSimulatedCylinderSensors(int number, bool enabled)
    {
        if (_disposed || !_cylinders.TryGetValue(number, out var cylinder) || cylinder.SimulateSensors == enabled) return;
        cylinder.SimulateSensors = enabled;
        TickCylinder();
        CylinderChanged?.Invoke(this, EventArgs.Empty);
    }

    public void TickCylinder()
    {
        if (_disposed) return;
        bool changed = false;
        foreach (var cylinder in _cylinders.Values)
        {
            var previous = cylinder.Block.Feedback;
            if (CardConnected) SimulateCylinderInputs(cylinder);
            else
            {
                if (cylinder.PlantCommand is not null) cylinder.PhysicalPosition = null;
                cylinder.PlantCommand = null;
                cylinder.InjectedSensors = null;
            }
            cylinder.Block.Tick(CardConnected, CanAdjust);
            changed |= previous != cylinder.Block.Feedback;
        }
        if (changed) CylinderChanged?.Invoke(this, EventArgs.Empty);
    }

    internal bool TryOperateCylinder(int number, string action, out string message)
    {
        if (!CanAdjust || !_cylinders.TryGetValue(number, out var cylinder))
        {
            message = "需手动调试、有效反馈和对应角色。";
            return false;
        }

        TickCylinder();
        bool accepted = action switch
        {
            "Retract" => cylinder.Block.TryStart(CylinderDirection.Retract),
            "Extend" => cylinder.Block.TryStart(CylinderDirection.Extend),
            "Reset" => cylinder.Block.TryReset(),
            _ => false
        };
        message = accepted ? (action == "Reset" ? "气缸报警已复位。" : "气缸请求已接受，等待到位反馈。")
            : "气缸请求未执行，请检查动作状态、反馈及报警。";
        CylinderChanged?.Invoke(this, EventArgs.Empty);
        return accepted;
    }

    internal string ConfigureCylinder(int number, CylinderSettings settings)
    {
        if (!CanAdjust || !_cylinders.TryGetValue(number, out var cylinder))
            return "需手动调试、有效反馈和对应角色。";
        TickCylinder();
        if (!cylinder.Block.CanConfigure(settings)) return "操作条件已变化，请重新打开参数设置。";
        if (cylinder.SettingsPath is { } path && !CylinderSettingsFile.TrySave(path, settings, out string? error))
            return "仿真气缸参数保存失败，当前参数未更新。" + error;

        // 保存与应用在同一个仿真调度线程内完成。
        cylinder.Block.TryConfigure(settings);
        cylinder.SettingsMessage = null;
        CylinderChanged?.Invoke(this, EventArgs.Empty);
        return cylinder.SettingsPath is null ? "仿真气缸参数已更新。" : "仿真气缸参数已保存。";
    }

    private void SimulateCylinderInputs(CylinderInstance cylinder)
    {
        CylinderDirection? command = cylinder.Block.Feedback switch
        {
            { RetractOutput: true, ExtendOutput: false } => CylinderDirection.Retract,
            { RetractOutput: false, ExtendOutput: true } => CylinderDirection.Extend,
            _ => null
        };
        if (command != cylinder.PlantCommand)
        {
            cylinder.PlantCommand = command;
            cylinder.PlantStarted = CylinderClock.GetTimestamp();
            if (command is not null && command != cylinder.PhysicalPosition) cylinder.PhysicalPosition = null;
        }
        if (cylinder.SimulateSensors && command is not null && CylinderClock.GetElapsedTime(cylinder.PlantStarted) >= PhysicalTravel)
            cylinder.PhysicalPosition = command;

        var next = (Retract: cylinder.SimulateSensors && cylinder.PhysicalPosition == CylinderDirection.Retract,
            Extend: cylinder.SimulateSensors && cylinder.PhysicalPosition == CylinderDirection.Extend);
        if (cylinder.InjectedSensors == next) return;
        var io = cylinder.Definition.Io;
        if (_simulation.SetInput(io.RetractInput.Bank, io.RetractInput.Bit, next.Retract) &&
            _simulation.SetInput(io.ExtendInput.Bank, io.ExtendInput.Bit, next.Extend)) cylinder.InjectedSensors = next;
    }

    private sealed class CylinderInstance(CylinderDefinition definition, CylinderFunctionBlock block,
        string? settingsPath, string? settingsMessage)
    {
        public CylinderDefinition Definition { get; } = definition;
        public CylinderFunctionBlock Block { get; } = block;
        public string? SettingsPath { get; } = settingsPath;
        public string? SettingsMessage { get; set; } = settingsMessage;
        public bool SimulateSensors { get; set; } = true;
        public CylinderDirection? PhysicalPosition { get; set; } = CylinderDirection.Retract;
        public CylinderDirection? PlantCommand { get; set; }
        public long PlantStarted { get; set; }
        public (bool Retract, bool Extend)? InjectedSensors { get; set; }
    }
}
