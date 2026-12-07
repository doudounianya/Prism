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

var xyProfile = profile.Snapshot();
xyProfile.Axes = [
    new() { Axis = AxisId.X, HardwareAxis = 1, Bus = MotionBusKind.EtherCAT },
    new() { Axis = AxisId.Y, HardwareAxis = 0, Bus = MotionBusKind.EtherCAT }
];
var xy = new CoordinateId("Verification.XY");
xyProfile.Coordinates = [new() { CoordinateId = xy, Axes = [AxisId.X, AxisId.Y] }];
var xySdk = new MockInovance { AxisCount = 2 };
var xyCard = new INOVANCEControlCard(xySdk);
try
{
    Check(xyCard.Initialize(xyProfile) && xyCard.SetAxisEnabled(null, true, out _), "mocked XY card initializes and enables two axes");
    var line = new TrajectorySegment(TrajectorySegmentKind.Line, 7, 2, 0, UserId: 31);
    Check(!xyCard.StartTrajectory(xy, [line], out _) && xySdk.XyLines.Count == 0,
        "unconfirmed Inovance interpolation never calls the SDK queue");
    Check(xyCard.TryClose() && xySdk.Closes == 1, "unconfirmed XY session closes without taking a coordinate");
    xyCard.Options.InterpolationProtocolConfirmed = true;
    Check(xyCard.Initialize(xyProfile) && xyCard.SetAxisEnabled(null, true, out _),
        "reopen with confirmed interpolation options");
    Check(xyCard.StartTrajectory(xy, [line], out var problem), "mocked XY submits line: " + problem);
    Check(xyCard.WaitForTrajectory(xy, TimeSpan.FromSeconds(3), CancellationToken.None, out problem),
        "mocked XY arrival and release: " + problem);
    var issued = xySdk.XyLines.Single();
    Check(issued.Axes.SequenceEqual(new short[] { 1, 0, -1 }) && issued.Endpoint.SequenceEqual(new[] { 7.0, 2.0 }) &&
          issued.UserId == 31, "XY SDK binding follows logical order and uses -1 only in the unused mapping slot");
    Check(xyCard.RefreshAxisState(null) && xyCard.AxisStates.Single(axis => axis.Axis == AxisId.X).ActualPosition == 7 &&
          xyCard.AxisStates.Single(axis => axis.Axis == AxisId.Y).ActualPosition == 2, "XY arrival checks real mapped positions");
    xySdk.RefuseCoordinateDeletion = true;
    Check(!xyCard.TryClose() && !xyCard.IsInitialized && xySdk.Closes == 1,
        "failed native cleanup invalidates motion feedback but retains the card for retry");
}
finally
{
    xySdk.RefuseCoordinateDeletion = false;
    Check(xyCard.TryClose() && xySdk.Closes == 2, "retry confirms coordinate cleanup and releases the card");
}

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
