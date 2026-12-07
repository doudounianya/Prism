using Company.Hardware.ControlCard;

namespace Company.FlyScan.Device;

/// <summary>拥有气缸调试会话。调用方负责周期调度，并提供当前模式、权限及设备互锁的准入结果。</summary>
public sealed class FlyScanCylinderSession : IDisposable
{
    private readonly object _gate = new();
    private readonly FlyScanDeviceService _device;
    private readonly Dictionary<int, CylinderFunctionBlock> _blocks;
    private bool _closing;
    private bool _closed;

    public FlyScanCylinderSession(IMotionController controller, MotionConfiguration profile, string mappingPath,
        Func<CylinderDefinition, CylinderSettings> settingsFor, TimeProvider? clock = null)
    {
        if (controller.IsInitialized)
            throw new InvalidOperationException("气缸会话需要独占未打开的控制卡。");
        profile = profile.Snapshot();
        var cylinders = CylinderIoConfiguration.Load(mappingPath);
        if (cylinders.Count == 0)
            throw new InvalidDataException("气缸会话需要至少配置一个气缸。");

        var settings = new Dictionary<int, CylinderSettings>();
        foreach (var cylinder in cylinders)
        {
            var io = cylinder.Io;
            if (io.RetractInput.Bank >= profile.InputBankCount || io.ExtendInput.Bank >= profile.InputBankCount ||
                io.RetractOutput.Bank >= profile.OutputBankCount || io.ExtendOutput.Bank >= profile.OutputBankCount)
                throw new InvalidDataException($"气缸 {cylinder.Number} 的点位超出控制卡配置的 DI／DO 组范围。");

            var value = settingsFor(cylinder);
            if (!value.IsValid()) throw new InvalidDataException($"气缸 {cylinder.Number} 的时间参数无效。");
            settings.Add(cylinder.Number, value);
        }

        Cylinders = cylinders;
        _device = new FlyScanDeviceService(controller, profile);
        try
        {
            var timeProvider = clock ?? TimeProvider.System;
            _blocks = cylinders.ToDictionary(item => item.Number,
                item => _device.CreateCylinder(item.Io, settings[item.Number], timeProvider));
            foreach (var (number, block) in _blocks)
            {
                if (!block.ObserveIdle())
                    throw new InvalidOperationException($"气缸 {number} 的 DI／DO 未完整读回，或方向输出处于 ON，未启动气缸会话。");
            }
        }
        catch
        {
            _device.Dispose();
            throw;
        }
    }

    public IReadOnlyList<CylinderDefinition> Cylinders { get; }

    public IReadOnlyList<AxisState> ReadAxes()
    {
        lock (_gate)
            return !_closed && _device.RefreshAxes() ? _device.AxisStates : [];
    }

    public IReadOnlyList<DigitalPointState>? ReadIo(bool input)
    {
        lock (_gate)
            return !_closed ? _device.ReadDigitalPoints(input) : null;
    }

    public bool TryOperateAxis(AxisId axis, string action, out string message)
    {
        lock (_gate)
        {
            if (!_closing && !_closed && _device.ReadAxis(axis) is { Mapped: true, EmergencyStop: false } state)
                return _device.OperateAxis(state, action, 0, out message);
            message = "轴反馈无效或当前轴不可操作。";
            return false;
        }
    }

    public bool TryStopAxis(AxisId axis, out string message)
    {
        lock (_gate)
        {
            if (!_closed) return _device.Stop(axis, StopMode.Decelerate, out message);
            message = "控制卡会话已关闭。";
            return false;
        }
    }

    public bool? ReadInput(CylinderIoPoint point)
    {
        lock (_gate)
        {
            if (_closing || !_device.IsInitialized) return null;
            var inputs = _device.ReadDigitalBank(point.Bank, input: true);
            return inputs?.GetValueOrDefault(point.Bit) is { Valid: true, Available: true } state ? state.Value : null;
        }
    }

    public bool TryConfigure(int number, CylinderSettings settings, Func<bool> persist, bool allowMotion)
    {
        lock (_gate)
        {
            if (!allowMotion || _closing || !_device.IsInitialized || !_blocks.TryGetValue(number, out var block))
                return false;
            block.Tick(connected: true, allowMotion: true);
            return block.CanConfigure(settings) && persist() && block.TryConfigure(settings);
        }
    }

    public CylinderFeedback ReadFeedback(int number)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            return _blocks[number].Feedback;
        }
    }

    public void Tick(bool allowMotion)
    {
        lock (_gate)
        {
            if (_closed) return;
            foreach (var block in _blocks.Values)
                block.Tick(_device.IsInitialized, allowMotion && !_closing);
        }
    }

    public bool TryStart(int number, CylinderDirection direction, bool allowMotion)
    {
        lock (_gate)
        {
            if (!allowMotion || _closing || !_device.IsInitialized || !_blocks.TryGetValue(number, out var block))
                return false;
            block.Tick(connected: true, allowMotion: true);
            return block.TryStart(direction);
        }
    }

    public bool TryReset(int number, bool allowMotion)
    {
        lock (_gate)
        {
            if (!allowMotion || _closing || !_device.IsInitialized || !_blocks.TryGetValue(number, out var block))
                return false;
            return block.TryReset();
        }
    }

    /// <summary>尝试关闭各气缸输出并确认读回。失败时保留会话供恢复后重试。</summary>
    public bool TryClose()
    {
        lock (_gate)
        {
            if (_closed) return true;
            _closing = true;
            bool outputsOff = true;
            foreach (var block in _blocks.Values) outputsOff &= block.TryDeactivate();
            if (!outputsOff) return false;

            _device.Dispose();
            _closed = true;
            return true;
        }
    }

    public void Dispose()
    {
        if (!TryClose())
            throw new InvalidOperationException("气缸方向输出未确认关闭。请在通信恢复后重试关闭会话。");
    }
}
