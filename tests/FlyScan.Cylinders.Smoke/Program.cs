using Company.FlyScan.Device;
using Company.FlyScan.Inovance;
using Company.Hardware.ControlCard;
using Company.Hardware.ControlCard.INOVANCE;
using Inovance.InoMotionCotrollerShop.InoServiceContract.EtherCATConfigApi;

string mapping = args.Single();
int assertions = 0;
var clock = new TestClock();
var profile = new MotionConfiguration
{
    Enabled = true, AllowNativeHardware = true, InputBankCount = 4, OutputBankCount = 4,
    Axes = [new AxisConfiguration { Axis = AxisId.X, HardwareAxis = 0, Bus = MotionBusKind.EtherCAT }],
    Coordinates = []
};
var settings = new CylinderSettings(new(20, 300, 100), new(20, 300, 100), false);

var disabled = new MockInovance();
Reject<InvalidOperationException>(() => Open(disabled, ProfileWithNativeDisabled()), "native hardware still requires explicit authorization");
Check(disabled.Opens == 0 && disabled.Writes.Count == 0, "disabled profile never opens the controller");

var insufficient = new MockInovance();
var narrow = profile.Snapshot();
narrow.OutputBankCount = 3;
Reject<InvalidDataException>(() => Open(insufficient, narrow), "mapping cannot enlarge the native IO range");
Check(insufficient.Opens == 0, "invalid map is rejected before opening a card");
var shortCard = new MockInovance { OutputPoints = 48 };
Reject<InvalidOperationException>(() => Open(shortCard, profile), "driver refuses IO groups beyond the read-back resource count");
Check(shortCard.Closes == 1 && shortCard.Writes.Count == 0, "resource mismatch releases the handle without writing DO");

var energized = new MockInovance();
energized.Outputs[2] = 2;
Reject<InvalidOperationException>(() => Open(energized, profile), "startup refuses an already-energized mapped DO");
Check(energized.Closes == 1 && energized.Writes.Count == 0, "startup does not reset pre-existing outputs");

var sdk = new MockInovance();
sdk.Inputs[2] = (1 << 0) | (1 << 6);
sdk.Outputs[3] = 1 << 15;
using var session = Open(sdk, profile);
Check(session.Cylinders.SequenceEqual(CylinderIoConfiguration.Load(mapping)), "the real driver composition reads the shared cylinder mapping");
Check(session.ReadFeedback(1) is { RetractInput: true, ExtendInput: false, Ready: true } &&
    session.ReadFeedback(2) is { RetractInput: true, ExtendInput: false, Ready: true },
    "the two retract inputs are decoded independently");
Check(!session.TryStart(1, CylinderDirection.Extend, allowMotion: false) && sdk.Writes.Count == 0,
    "missing application authorization forbids output");

Check(session.TryStart(1, CylinderDirection.Extend, true) && session.TryStart(2, CylinderDirection.Extend, true),
    "both cylinders accept simultaneous extension");
Check(sdk.Writes.Where(write => write.Value == 1).Select(write => write.Point).SequenceEqual(new short[] { 33, 57 }),
    "extension writes only the mapped SDK bit numbers");
Check(sdk.Outputs[2] == 2 && sdk.Outputs[3] == ((1 << 15) | (1 << 9)),
    "extension leaves the opposite coils and unrelated DO untouched");

sdk.Inputs[2] = 1 << 1;
Step(140);
Step(160);
Check(session.ReadFeedback(1) is { Reached: CylinderDirection.Extend, ExtendOutput: false, ActionCount: 1 } &&
    session.ReadFeedback(2) is { Command: CylinderDirection.Extend, Reached: null, ExtendOutput: true },
    "cylinder one arrival clears its coil while cylinder two continues waiting");
Step(300);
Check(session.ReadFeedback(2) is { Alarm: CylinderAlarm.ExtendTimeout, RetractOutput: false, ExtendOutput: false } &&
    session.ReadFeedback(1) is { Alarm: CylinderAlarm.None, Reached: CylinderDirection.Extend },
    "one timeout clears only its own coils and leaves the other cylinder confirmed");

Check(!session.TryReset(2, false) && session.TryReset(2, true) && session.ReadFeedback(2).Alarm == CylinderAlarm.None,
    "a timeout can be reset with current IO and authorization");
Check(session.TryStart(1, CylinderDirection.Retract, true) && session.TryStart(2, CylinderDirection.Retract, true),
    "both cylinders accept retraction");
Check(sdk.Outputs[2] == 1 && sdk.Outputs[3] == ((1 << 15) | (1 << 4)),
    "retraction selects the two separate retract outputs");
sdk.Inputs[2] = (1 << 0) | (1 << 6);
Step(440);
Step(460);
Check(session.Cylinders.All(cylinder => session.ReadFeedback(cylinder.Number) is
    { Reached: CylinderDirection.Retract, RetractOutput: false, ExtendOutput: false }),
    "both retractions complete on their own DI feedback");

Check(session.TryStart(2, CylinderDirection.Extend, true), "the second cylinder can extend after reset");
sdk.Inputs[2] = 1;
sdk.Inputs[3] = 1 << 7;
Step(580);
Step(600);
Check(session.ReadFeedback(2) is { ActionCount: 2, Reached: CylinderDirection.Extend } &&
    session.ReadFeedback(1) is { ActionCount: 2, Reached: CylinderDirection.Retract },
    "the second extension reads the mapped input on a different bank");

Check(session.TryStart(2, CylinderDirection.Retract, true), "a new action can be interrupted by bus loss");
sdk.Operational = false;
Step(620);
Check(session.ReadFeedback(2) is { Ready: false, Reached: null, Alarm: CylinderAlarm.FeedbackLost } &&
    !session.TryStart(1, CylinderDirection.Extend, true), "a non-OP bus invalidates feedback and prevents new DO energization");
Check(!session.TryClose() && sdk.Closes == 0, "shutdown remains retryable when OFF readback is unavailable");
sdk.Operational = true;
Check(!session.TryStart(1, CylinderDirection.Extend, true), "a session awaiting shutdown cannot accept a new command");
Check(session.TryClose() && sdk.Closes == 1 && sdk.Outputs[2] == 0 && sdk.Outputs[3] == (1 << 15),
    "recovered shutdown confirms both cylinder outputs are OFF, preserves unrelated IO, and closes once");

Console.WriteLine($"FlyScan Inovance cylinder smoke: {assertions} assertions passed.");

FlyScanCylinderSession Open(MockInovance fake, MotionConfiguration configuration) =>
    InovanceCylinders.Open(new INOVANCEControlCard(fake, clock), configuration, mapping, _ => settings, clock);

MotionConfiguration ProfileWithNativeDisabled()
{
    var copy = profile.Snapshot();
    copy.AllowNativeHardware = false;
    return copy;
}

void Step(int milliseconds)
{
    clock.Now = TimeSpan.FromMilliseconds(milliseconds);
    session.Tick(allowMotion: true);
}

void Reject<T>(Func<FlyScanCylinderSession> start, string message) where T : Exception
{
    try { using var unexpected = start(); }
    catch (T) { Check(true, message); return; }
    Check(false, message);
}

void Check(bool result, string message)
{
    if (!result) throw new InvalidOperationException(message);
    assertions++;
    Console.WriteLine("PASS " + message);
}

sealed class TestClock : TimeProvider
{
    public TimeSpan Now { get; set; }
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Now.Ticks;
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + Now;
}

sealed class MockInovance : IInovanceApi
{
    public ushort[] Inputs { get; } = new ushort[4];
    public ushort[] Outputs { get; } = new ushort[4];
    public List<(short Point, short Value)> Writes { get; } = [];
    public short OutputPoints { get; init; } = 64;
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
        resource.axNum = 1;
        resource.diNum = 64;
        resource.doNum = OutputPoints;
        return 0;
    }

    public uint IMC_GetAxBondCfg(ulong handle, short axis, ref short type, ref short output, ref short encoder)
    {
        type = 1;
        output = 0;
        return 0;
    }

    public uint IMC_GetAxEquiv(ulong handle, short axis, double[] result, short count) { result[0] = new AxisConfiguration().PulsesPerUnit; return 0; }
    public uint IMC_GetAxSts(ulong handle, short axis, int[] result, short count) => 0;
    public uint IMC_GetAxPrfPos(ulong handle, short axis, double[] result, short count) => 0;
    public uint IMC_GetAxEncPos(ulong handle, short axis, double[] result, short count) => 0;
    public uint IMC_GetAxPrfVel(ulong handle, short axis, double[] result, short count) => 0;
    public uint IMC_GetAxEncVel(ulong handle, short axis, double[] result, short count) => 0;
    public uint IMC_GetAxPrfAcc(ulong handle, short axis, double[] result, short count) => 0;
    public uint IMC_GetAxEncAcc(ulong handle, short axis, double[] result, short count) => 0;
    public uint IMC_AxMoveStop(ulong handle, short axis, short stopType) => 0;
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
