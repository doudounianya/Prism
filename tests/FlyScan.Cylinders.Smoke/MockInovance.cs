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
    public bool Operational { get; set; } = true;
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
    public uint IMC_GetAxPrfPos(ulong handle, short axis, double[] result, short count) => 0;
    public uint IMC_GetAxEncPos(ulong handle, short axis, double[] result, short count) => 0;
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
        Interlocked.Increment(ref Stops[axis]);
        Volatile.Write(ref Velocity[axis], 0);
        Interlocked.And(ref AxisStatus[axis], ~unchecked((int)ImcApi.AX_BUSY_BIT));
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
