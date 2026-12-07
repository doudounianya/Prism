using Company.Hardware.ControlCard;
using Company.Hardware.ControlCard.INOVANCE;
using Inovance.InoMotionCotrollerShop.InoServiceContract.EtherCATConfigApi;

internal sealed class MockInovance : IInovanceApi
{
    public ushort[] Inputs { get; } = new ushort[4];
    public ushort[] Outputs { get; } = new ushort[4];
    public List<(short Point, short Value)> Writes { get; } = [];
    public short OutputPoints { get; init; } = 64;
    public short AxisCount { get; init; } = 1;
    public int[] AxisStatus { get; } = new int[2];
    public short[] HomingStatus { get; } = [ImcApi.HOME_INTERRUPTED_OR_NOT_START, ImcApi.HOME_INTERRUPTED_OR_NOT_START];
    public double[] Velocity { get; } = new double[2];
    public int[] JogStarts { get; } = new int[2];
    public int[] Stops { get; } = new int[2];
    public short[] LastStopModes { get; } = new short[2];
    public bool Operational { get; set; } = true;
    public bool RefuseCoordinateDeletion { get; set; }
    private short[]? _coordinateAxes;
    private short _ahead;
    private short _incMode;
    private double _stopDeceleration, _ratio, _trajectoryVelocity, _trajectoryAcceleration, _trajectoryDeceleration;
    private double[]? _endpoint;
    private readonly double[] _positions = new double[2];
    private ImcApi.TCrdAdvParam _advanced;
    public List<(short[] Axes, double[] Endpoint, int UserId)> XyLines { get; } = [];

    public uint IMC_CrdGetMtSysParam(ulong handle, short coordinate, short[] axes, ref short ahead, ref double stopDeceleration)
    {
        if (_coordinateAxes is null) return ImcApi.ERR_CRD_NOT_EXIST;
        _coordinateAxes.CopyTo(axes, 0);
        ahead = _ahead;
        stopDeceleration = _stopDeceleration;
        return 0;
    }
    public uint IMC_CrdSetMtSys(ulong handle, short coordinate, short[] axes, short ahead, double deceleration)
    { _coordinateAxes = axes.ToArray(); _ahead = ahead; _stopDeceleration = deceleration; return 0; }
    public uint IMC_CrdSetIncMode(ulong handle, short coordinate, short mode) { _incMode = mode; return 0; }
    public uint IMC_CrdGetIncMode(ulong handle, short coordinate, ref short mode) { mode = _incMode; return 0; }
    public uint IMC_CrdSetAdvParam(ulong handle, short coordinate, ref ImcApi.TCrdAdvParam value) { _advanced = value; return 0; }
    public uint IMC_CrdGetAdvParam(ulong handle, short coordinate, ref ImcApi.TCrdAdvParam value) { value = _advanced; return 0; }
    public uint IMC_CrdSetRatio(ulong handle, short coordinate, double ratio) { _ratio = ratio; return 0; }
    public uint IMC_CrdGetRatio(ulong handle, short coordinate, ref double ratio) { ratio = _ratio; return 0; }
    public uint IMC_CrdSetZeroFlag(ulong handle, short coordinate, short flag) => 0;
    public uint IMC_CrdSetTrajVel(ulong handle, short coordinate, double velocity) { _trajectoryVelocity = velocity; return 0; }
    public uint IMC_CrdGetTrajVel(ulong handle, short coordinate, ref double velocity) { velocity = _trajectoryVelocity; return 0; }
    public uint IMC_CrdSetTrajAccAndDec(ulong handle, short coordinate, double acceleration, double deceleration)
    { _trajectoryAcceleration = acceleration; _trajectoryDeceleration = deceleration; return 0; }
    public uint IMC_CrdGetTrajAccAndDec(ulong handle, short coordinate, ref double acceleration, ref double deceleration)
    { acceleration = _trajectoryAcceleration; deceleration = _trajectoryDeceleration; return 0; }
    public uint IMC_CrdGetStatus(ulong handle, short coordinate, ref short status) { status = 0; return 0; }
    public uint IMC_CrdGetSpace(ulong handle, short coordinate, ref int space) { space = 100; return 0; }
    public uint IMC_CrdEndData(ulong handle, short coordinate, ref short finished) { finished = 1; return 0; }
    public uint IMC_CrdGetArrivalSts(ulong handle, short coordinate, ref short status) { status = 1; return 0; }
    public uint IMC_CrdLineXY(ulong handle, short coordinate, double[] endpoint, int userId)
    {
        _endpoint = endpoint.ToArray();
        XyLines.Add((_coordinateAxes!.ToArray(), _endpoint, userId));
        return 0;
    }
    public uint IMC_CrdStart(ulong handle, short coordinate)
    {
        for (int dimension = 0; dimension < _endpoint!.Length; dimension++)
            _positions[_coordinateAxes![dimension]] = _endpoint[dimension];
        return 0;
    }
    public uint IMC_CrdStop(ulong handle, short coordinate, short stopType) => 0;
    public uint IMC_CrdClrData(ulong handle, short coordinate) { _endpoint = null; return 0; }
    public uint IMC_CrdClrError(ulong handle, short coordinate) => 0;
    public uint IMC_CrdDeleteMtSys(ulong handle, short coordinate)
    {
        if (RefuseCoordinateDeletion) return uint.MaxValue;
        _coordinateAxes = null;
        return 0;
    }

    public bool DelayStopFeedback { get; set; }
    public int Opens { get; private set; }
    public int Closes { get; private set; }

    public uint IMC_GetCardsNum(ref int count) { count = 1; return 0; }
    public uint IMC_OpenCardHandle(int card, ref ulong handle) { Opens++; handle = 1; return 0; }
    public uint IMC_CloseCardHandle(ulong handle) { Closes++; return 0; }
    public uint IMC_GetHwSysPara(ulong handle, ref short cycle, ref short type) { cycle = 1; type = 1; return 0; }
    public uint IMC_GetECATMasterSts(ulong handle, ref uint status) { status = Operational ? ImcApi.EC_MASTER_OP : 4; return 0; }
    public uint IMC_GetCardResource(ulong handle, ref ImcApi.TRsouresNum resource)
    {
        resource.axNum = AxisCount;
        resource.diNum = 64;
        resource.doNum = OutputPoints;
        return 0;
    }

    public uint IMC_GetAxBondCfg(ulong handle, short axis, ref short type, ref short output, ref short encoder)
    {
        type = 1;
        output = axis;
        return 0;
    }

    public uint IMC_GetAxEquiv(ulong handle, short axis, double[] result, short count) { result[0] = new AxisConfiguration().PulsesPerUnit; return 0; }
    public uint IMC_GetAxSts(ulong handle, short axis, int[] result, short count) { result[0] = Volatile.Read(ref AxisStatus[axis]); return 0; }
    public uint IMC_GetAxPrfPos(ulong handle, short axis, double[] result, short count) => IMC_GetAxEncPos(handle, axis, result, count);
    public uint IMC_GetAxEncPos(ulong handle, short axis, double[] result, short count) { result[0] = _positions[axis]; return 0; }
    public uint IMC_GetAxPrfVel(ulong handle, short axis, double[] result, short count) { result[0] = Volatile.Read(ref Velocity[axis]); return 0; }
    public uint IMC_GetAxEncVel(ulong handle, short axis, double[] result, short count) => IMC_GetAxPrfVel(handle, axis, result, count);
    public uint IMC_GetAxPrfAcc(ulong handle, short axis, double[] result, short count) => 0;
    public uint IMC_GetAxEncAcc(ulong handle, short axis, double[] result, short count) => 0;
    public uint IMC_AxServoOn(ulong handle, short axis, short count)
    {
        Interlocked.Or(ref AxisStatus[axis], unchecked((int)ImcApi.AX_SVON_BIT));
        return 0;
    }

    public uint IMC_AxServoOff(ulong handle, short axis, short count)
    {
        Interlocked.And(ref AxisStatus[axis], ~unchecked((int)ImcApi.AX_SVON_BIT));
        return 0;
    }

    public uint IMC_GetHomingStatus(ulong handle, short axis, ref short status)
    {
        status = Volatile.Read(ref HomingStatus[axis]);
        return 0;
    }

    public uint IMC_StartHomingInUnit(ulong handle, short axis, ref ImcApi.THomingParaInUint parameters)
    {
        Interlocked.Or(ref AxisStatus[axis], unchecked((int)ImcApi.AX_BUSY_BIT));
        Volatile.Write(ref HomingStatus[axis], ImcApi.HOME_IN_PROGRESS);
        return 0;
    }

    public uint IMC_FinishHoming(ulong handle, short axis)
    {
        Interlocked.And(ref AxisStatus[axis], ~unchecked((int)ImcApi.AX_BUSY_BIT));
        return 0;
    }

    public uint IMC_SetSingleAxMvPara(ulong handle, short axis, double velocity, double acceleration, double deceleration) => 0;
    public uint IMC_StartJogMove(ulong handle, short axis, double velocity)
    {
        Interlocked.Increment(ref JogStarts[axis]);
        Volatile.Write(ref Velocity[axis], velocity);
        Interlocked.Or(ref AxisStatus[axis], unchecked((int)ImcApi.AX_BUSY_BIT));
        return 0;
    }

    public uint IMC_AxMoveStop(ulong handle, short axis, short stopType)
    {
        Volatile.Write(ref LastStopModes[axis], stopType);
        Interlocked.Increment(ref Stops[axis]);
        if (!DelayStopFeedback)
        {
            Volatile.Write(ref Velocity[axis], 0);
            Interlocked.And(ref AxisStatus[axis], ~unchecked((int)ImcApi.AX_BUSY_BIT));
        }
        return 0;
    }
    public uint IMC_GetEcatPackDi(ulong handle, short start, short[] result, short count)
    {
        for (int i = 0; i < count; i++) result[i] = unchecked((short)Inputs[start + i]);
        return 0;
    }

    public uint IMC_GetEcatPackDo(ulong handle, short start, short[] result, short count)
    {
        for (int i = 0; i < count; i++) result[i] = unchecked((short)Outputs[start + i]);
        return 0;
    }

    public uint IMC_SetEcatDoBit(ulong handle, short point, short value)
    {
        Writes.Add((point, value));
        int bank = point / 16;
        int mask = 1 << (point % 16);
        Outputs[bank] = (ushort)(value == 0 ? Outputs[bank] & ~mask : Outputs[bank] | mask);
        return 0;
    }
}
