using Company.Hardware.ControlCard;

namespace Company.FlyScan.Device;

public enum CylinderDirection { Retract, Extend }

public enum CylinderAlarm
{
    None, ExtendTimeout, RetractTimeout, ConflictingInputs, FeedbackLost, OutputFault
}

public sealed record CylinderTiming(int ArrivalDelay, int Timeout, int SimulationTime)
{
    internal bool IsValid => ArrivalDelay >= 0 && Timeout > ArrivalDelay &&
        Timeout <= 60_000 && SimulationTime is > 0 and <= 60_000;
}

public sealed record CylinderSettings(CylinderTiming Retract, CylinderTiming Extend, bool VirtualSensor)
{
    public bool IsValid() => Retract is { IsValid: true } && Extend is { IsValid: true };
    public CylinderTiming For(CylinderDirection direction) => direction == CylinderDirection.Retract ? Retract : Extend;
}

public readonly record struct CylinderIoPoint(uint Bank, int Bit);

public readonly record struct CylinderIo(CylinderIoPoint RetractInput, CylinderIoPoint ExtendInput,
    CylinderIoPoint RetractOutput, CylinderIoPoint ExtendOutput)
{
    public CylinderIo(uint bank, int retractInput, int extendInput, int retractOutput, int extendOutput)
        : this(new(bank, retractInput), new(bank, extendInput), new(bank, retractOutput), new(bank, extendOutput)) { }

    public CylinderIoPoint Output(CylinderDirection direction) =>
        direction == CylinderDirection.Retract ? RetractOutput : ExtendOutput;
}

public sealed record CylinderFeedback(bool? RetractInput, bool? ExtendInput, bool? RetractOutput, bool? ExtendOutput,
    CylinderDirection? Command, CylinderDirection? Reached, CylinderAlarm Alarm,
    int RetractElapsed, int ExtendElapsed, int ActionCount)
{
    public bool Ready => RetractInput.HasValue && ExtendInput.HasValue && RetractOutput.HasValue && ExtendOutput.HasValue;
}

/// <summary>管理分配给气缸的方向输出和到位确认。由设备调度线程串行调用。</summary>
public sealed class CylinderFunctionBlock
{
    private readonly FlyScanDeviceService _device;
    private readonly CylinderIo _io;
    private readonly TimeProvider _clock;
    private CylinderDirection? _moving, _virtualPosition, _confirmed;
    private long _started;
    private long? _arrival;
    private bool _clearRequired;
    private CylinderAlarm _alarm;
    private int _retractElapsed, _extendElapsed, _actionCount;

    internal CylinderFunctionBlock(FlyScanDeviceService device, CylinderIo io, CylinderSettings settings, TimeProvider clock)
    {
        if (new[] { io.RetractInput, io.ExtendInput, io.RetractOutput, io.ExtendOutput }.Any(point => point.Bit is < 0 or >= 16) ||
            io.RetractInput == io.ExtendInput || io.RetractOutput == io.ExtendOutput)
            throw new ArgumentException("气缸需要两个独立输入和两个独立输出。", nameof(io));
        _device = device;
        _io = io;
        _clock = clock;
        if (!settings.IsValid())
            throw new ArgumentException("气缸延时配置无效。", nameof(settings));
        Settings = settings;
    }

    public CylinderSettings Settings { get; private set; }
    public CylinderFeedback Feedback { get; private set; } =
        new(null, null, null, null, null, null, CylinderAlarm.None, 0, 0, 0);

    public bool CanConfigure(CylinderSettings settings) =>
        _moving is null && _alarm == CylinderAlarm.None && Feedback.Ready && settings.IsValid();

    public bool TryConfigure(CylinderSettings settings)
    {
        if (!CanConfigure(settings)) return false;
        if (Settings.VirtualSensor != settings.VirtualSensor)
        {
            _virtualPosition = null;
            _confirmed = null;
        }
        Settings = settings;
        Publish(Read());
        return true;
    }

    public bool TryStart(CylinderDirection direction)
    {
        if (!Enum.IsDefined(direction) || _moving is not null || _alarm != CylinderAlarm.None || _clearRequired) return false;
        var before = Read();
        if (!before.Ready || InputsConflict(before)) return false;
        if (!ClearOutputs() || !Write(_io.Output(direction), true) ||
            Read() is not { Ready: true } io || !OutputMatches(io, direction))
        {
            Latch(CylinderAlarm.OutputFault, connected: true);
            Publish(Read());
            return false;
        }

        _moving = direction;
        _confirmed = null;
        _virtualPosition = null;
        _started = _clock.GetTimestamp();
        _arrival = null;
        Publish(io);
        return true;
    }

    public bool TryReset()
    {
        if (_moving is not null) return false;
        var io = Read();
        if (!io.Ready || InputsConflict(io)) return false;
        if (!ClearOutputs())
        {
            Latch(CylinderAlarm.OutputFault, connected: true);
            Publish(Read());
            return false;
        }
        _alarm = CylinderAlarm.None;
        Publish(Read());
        return true;
    }

    internal bool ObserveIdle()
    {
        var io = Read();
        if (InputsConflict(io)) _alarm = CylinderAlarm.ConflictingInputs;
        Publish(io);
        return io is { Ready: true, RetractOutput: false, ExtendOutput: false };
    }

    internal bool TryDeactivate()
    {
        Stop(connected: true);
        if (_clearRequired) _alarm = CylinderAlarm.OutputFault;
        Publish(Read());
        return !_clearRequired;
    }

    public void Tick(bool connected, bool allowMotion)
    {
        if (!connected)
        {
            if (_moving is not null) Latch(CylinderAlarm.FeedbackLost, connected: false);
            else InvalidatePosition();
            Publish(default);
            return;
        }

        if (_clearRequired) ClearOutputs();
        var io = Read();
        if (!io.Ready)
        {
            if (_moving is not null)
            {
                Latch(CylinderAlarm.FeedbackLost, connected: true);
                io = Read();
            }
            else InvalidatePosition();
            Publish(io);
            return;
        }

        if (InputsConflict(io))
        {
            if (_alarm != CylinderAlarm.ConflictingInputs)
            {
                Latch(CylinderAlarm.ConflictingInputs, connected: true);
                io = Read();
            }
        }
        else if (_moving is { } direction)
        {
            if (!allowMotion)
            {
                Stop(connected: true);
                if (_clearRequired) _alarm = CylinderAlarm.OutputFault;
                io = Read();
            }
            else if (!OutputMatches(io, direction))
            {
                Latch(CylinderAlarm.OutputFault, connected: true);
                io = Read();
            }
            else if (Advance(direction, io))
                io = Read();
        }
        else if (io is { RetractOutput: true } or { ExtendOutput: true })
        {
            Latch(CylinderAlarm.OutputFault, connected: true);
            io = Read();
        }
        Publish(io);
    }

    private bool Advance(CylinderDirection direction, IoSample io)
    {
        var now = _clock.GetTimestamp();
        var elapsed = _clock.GetElapsedTime(_started, now);
        var timing = Settings.For(direction);
        if (elapsed.TotalMilliseconds >= timing.Timeout)
        {
            Latch(direction == CylinderDirection.Extend ? CylinderAlarm.ExtendTimeout : CylinderAlarm.RetractTimeout, connected: true);
            return true;
        }

        if (Settings.VirtualSensor && elapsed.TotalMilliseconds >= timing.SimulationTime)
            _virtualPosition = direction;

        if (Sensed(io, direction))
        {
            _arrival ??= now;
            if (_clock.GetElapsedTime(_arrival.Value, now).TotalMilliseconds >= timing.ArrivalDelay)
            {
                Stop(connected: true);
                if (_clearRequired) _alarm = CylinderAlarm.OutputFault;
                else
                {
                    _confirmed = direction;
                    if (Settings.VirtualSensor) _virtualPosition = direction;
                    _actionCount++;
                }
                return true;
            }
        }
        else _arrival = null;
        return false;
    }

    private void InvalidatePosition()
    {
        _confirmed = null;
        _virtualPosition = null;
        _clearRequired = true;
    }

    private void Latch(CylinderAlarm alarm, bool connected)
    {
        _alarm = alarm;
        Stop(connected);
    }

    private void Stop(bool connected)
    {
        if (_moving is { } direction)
        {
            int elapsed = (int)Math.Min(int.MaxValue, _clock.GetElapsedTime(_started).TotalMilliseconds);
            if (direction == CylinderDirection.Extend) _extendElapsed = elapsed;
            else _retractElapsed = elapsed;
        }
        _moving = null;
        _confirmed = null;
        _virtualPosition = null;
        _arrival = null;
        _clearRequired = true;
        if (connected) ClearOutputs();
    }

    private bool ClearOutputs()
    {
        bool retract = Write(_io.RetractOutput, false);
        bool extend = Write(_io.ExtendOutput, false);
        var outputs = _device.ReadDigitalPoints(input: false);
        _clearRequired = !retract || !extend || ReadBit(outputs, _io.RetractOutput) != false ||
            ReadBit(outputs, _io.ExtendOutput) != false;
        return !_clearRequired;
    }

    private bool Write(CylinderIoPoint point, bool value) => _device.WriteOutput(point.Bank, point.Bit, value, out _);

    private IoSample Read()
    {
        var inputs = _device.ReadDigitalPoints(input: true);
        var outputs = _device.ReadDigitalPoints(input: false);
        return new(ReadBit(inputs, _io.RetractInput), ReadBit(inputs, _io.ExtendInput),
            ReadBit(outputs, _io.RetractOutput), ReadBit(outputs, _io.ExtendOutput));
    }

    private static bool? ReadBit(IReadOnlyList<DigitalPointState>? points, CylinderIoPoint point) =>
        points?.FirstOrDefault(state => state.Bank == point.Bank && state.Bit == point.Bit)
            is { Valid: true, Available: true } state ? state.Value : null;

    private bool InputsConflict(IoSample io) =>
        !Settings.VirtualSensor && io is { RetractInput: true, ExtendInput: true };

    private static bool OutputMatches(IoSample io, CylinderDirection direction) =>
        io.RetractOutput == (direction == CylinderDirection.Retract) && io.ExtendOutput == (direction == CylinderDirection.Extend);

    private bool Sensed(IoSample io, CylinderDirection direction) =>
        Settings.VirtualSensor ? _virtualPosition == direction :
        (direction == CylinderDirection.Retract ? io.RetractInput : io.ExtendInput) == true;

    private void Publish(IoSample io)
    {
        var reached = io.Ready && _confirmed is { } direction && Sensed(io, direction) ? _confirmed : null;
        Feedback = new CylinderFeedback(io.RetractInput, io.ExtendInput, io.RetractOutput, io.ExtendOutput,
            _moving, reached, _alarm, _retractElapsed, _extendElapsed, _actionCount);
    }

    private readonly record struct IoSample(bool? RetractInput, bool? ExtendInput, bool? RetractOutput, bool? ExtendOutput)
    {
        public bool Ready => RetractInput.HasValue && ExtendInput.HasValue && RetractOutput.HasValue && ExtendOutput.HasValue;
    }
}
