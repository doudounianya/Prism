using System.Net;
using System.Net.Sockets;
using Company.Hardware.PLC.OpcUa.Options;
using Company.PlcHmi.Plc.Writing;
using System.Reflection;
using Company.Hardware.PLC.Models;
using Company.Hardware.PLC.OpcUa;
using Company.Hardware.PLC.OpcUa.Models;
using Company.PlcHmi.Configuration.Services.PLC;
using Company.PlcHmi.Main.Services.PLC;
using Company.PlcHmi.Shared.PLC.Capacity.Models;
using Company.PlcHmi.Shared.PLC.Configuration;
using Company.PlcHmi.Shared.PLC.Runtime.Models;
using Opc.Ua;

internal static partial class Program
{
    private static async Task<int> VerifyInoProShopV22(string workbook, string legacyWorkbook)
    {
        var loader = new PlcBindingConfigProvider(new(), new());
        var legacy = await loader.LoadAsync(legacyWorkbook);
        Check(legacy.Success && !legacy.Configuration!.Devices.Any(device => device.Enabled), "legacy template still loads offline");
        Check(new OpcUaBindingAddress("urn:test", "s=Legacy", null).ToString() ==
              "OpcUaBindingAddress { NamespaceUri = urn:test, NodeIdentifier = s=Legacy, ArrayIndex =  }",
            "legacy production address fingerprint input is preserved");

        var loaded = await loader.LoadAsync(workbook);
        if (!loaded.Success)
            Console.Error.WriteLine(string.Join(Environment.NewLine, loaded.Diagnostics.Where(d => d.Severity == PlcDiagnosticSeverity.Error)));
        Check(loaded.Success && !loaded.Configuration!.Devices.Any(device => device.Enabled), "V2.2 workbook loads with all devices disabled");
        var config = loaded.Configuration!;
        var points = config.Variables.Where(point => point.Enabled).ToDictionary(point => point.LogicalId);
        Check(points.Count > 0 && points.Values.All(point => point.Access == PlcAccess.Read),
            "V2.2 mapped points are read-only");
        bool Matches(string id, string member, PlcDataType type, int? index = null, int? column = null) =>
            points.GetValueOrDefault(id) is { Address: OpcUaBindingAddress address } point && point.DataType == type &&
            address.NodeIdentifier.EndsWith(".Application." + member, StringComparison.Ordinal) &&
            address.ArrayIndex == index && address.ArrayColumn == column;

        const string modeRoot = "System.st_ModeStatusD.";
        Check(Matches("UnitMode[0].Mode", modeRoot + "eMode", PlcDataType.Int16) &&
              Matches("UnitMode[0].Status", modeRoot + "eStatus", PlcDataType.Int16),
            "V2.2 mode and status read the exported Int16 enum members");
        (string Suffix, string Member)[] modeFeedback =
        [
            ("Action[0]", "bButtonSelector"), ("Action[1]", "bButtonStart"),
            ("Action[2]", "bButtonPause"), ("Action[3]", "bButtonStop"),
            ("Action[6]", "bButtonDebug"), ("Action[7]", "bButtonInit"),
            ("Action[8]", "bButtonMaintenance"), ("Signal[0]", "bSignalInitDone"),
            ("Signal[1]", "bSignalPause"), ("Signal[2]", "bSignalFault"),
            ("Signal[4]", "bSignalRunMatch"), ("Signal[5]", "bSignalEStop")
        ];
        Check(modeFeedback.All(pair => Matches("UnitMode[0]." + pair.Suffix, modeRoot + pair.Member, PlcDataType.Bool)) &&
              points.Values.Where(point => point.ComponentId == "UnitMode[0]").All(point => point.AcquisitionGroup == "PAGE.Active") &&
              points.Keys.Count(id => id.StartsWith("UnitMode[0].", StringComparison.Ordinal)) == modeFeedback.Length + 2,
            "mode feedback includes exactly the published page fields");
        Check(Matches("IO.DO[30].15", "IO.st_HMI_DO[30].abIndex", PlcDataType.Bool, 15) &&
              Matches("Axis[0].ActualPosition", "Axis.st_AxisD[0].lrActPos", PlcDataType.Double) &&
              Matches("Axis[0].st_Parameter.i_Abs_Pos[29]", "Axis.st_AxisP[0].alrAbsPos", PlcDataType.Double, 29) &&
              Matches("CYL[0].Parameters.Retract.ArrivalDelay", "Cylinder.st_CylinderP[0].tRetTimeAt", PlcDataType.Int32) &&
              Matches("Alarm[1000]", "Alarm.b_Warn", PlcDataType.Bool, 1000) &&
              Matches("Capacity[0].Shift[13].Hour[11].Quantity", "Capacity.st_CapacityD.audShiftHour[13,11]", PlcDataType.UInt32),
            "V2.2 paths, native types and upper array boundaries agree with the export");
        Check(Enumerable.Range(0, 32).All(axis => Enumerable.Range(0, 30).All(position =>
                Matches($"Axis[{axis}].st_Parameter.i_Abs_Pos[{position}]", $"Axis.st_AxisP[{axis}].alrAbsPos", PlcDataType.Double, position) &&
                Matches($"Axis[{axis}].st_Parameter.i_Rel_Pos[{position}]", $"Axis.st_AxisP[{axis}].alrRelPos", PlcDataType.Double, position))),
            "each of 32 axes has all 30 absolute and relative position bindings");

        VerifyV22MatrixRead();
        var diagnostics = new ProcessBindingCatalog(loader);
        Check(diagnostics.Phases("PLC01", "W01.P01", "Diagnostics").SequenceEqual(
                ["Gantry", "EtherCAT", "RTC", "TcpClient", "TcpServer", "Udp"]),
            "diagnostic groups are visible through the existing PLC HMI navigation");
        await VerifyV22Capacity(config);
        return 0;
    }

    private static async Task<int> VerifyInoProShopV22ComponentWrites(string workbook)
    {
        var loader = new PlcBindingConfigProvider(new(), new());
        var loaded = await loader.LoadAsync(workbook);
        Check(loaded.Success && !loaded.Configuration!.Devices.Any(device => device.Enabled),
            "V2.2 component write workbook loads with the PLC disabled");
        var config = loaded.Configuration!;
        var enabled = config with
        {
            Devices = config.Devices.Select(d => d.Id == "PLC01"
                ? d with { Enabled = true, SecurityMode = "None", SecurityPolicy = "None" }
                : d).ToArray()
        };
        var validate = typeof(PlcBindingValidator).GetMethod("Validate", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var diagnostics = (IEnumerable<PlcConfigurationDiagnostic>)validate.Invoke(new PlcBindingValidator(), [enabled])!;
        var errors = diagnostics.Where(d => d.Severity == PlcDiagnosticSeverity.Error).ToArray();
        if (errors.Length > 0) Console.Error.WriteLine(string.Join(Environment.NewLine, errors.AsEnumerable()));
        Check(errors.Length == 0, "the V2.2 write workbook passes strict validation with PLC01 enabled in memory");

        var points = enabled.ActiveVariables.ToDictionary(point => point.LogicalId);
        var writable = points.Values.Where(point => point.Access.HasFlag(PlcAccess.Write)).ToArray();
        Check(writable.Length > 0 && writable.All(point => point.Category is "轴" or "气缸") &&
              !points.ContainsKey("UnitMode[0].Request.Debug"),
            "only axis and cylinder bindings can write; debug derives from PLC feedback");

        const string prefix = "|var|Inovance-PLC.Application.";
        bool CanWrite(string key, string member, PlcAccess access) =>
            points.TryGetValue(key, out var binding) && binding.Access == access &&
            binding.Address is OpcUaBindingAddress { ArrayIndex: null, ArrayColumn: null } address &&
            address.NodeIdentifier == "s=" + prefix + member;

        Check(Enumerable.Range(0, 32).All(axis => Enumerable.Range(0, 30).All(slot =>
                  CanWrite($"Axis[{axis}].Positions[{slot}].Run", $"Axis.st_AxisD[{axis}].abAbsOn[{slot}]", PlcAccess.Write) &&
                  CanWrite($"Axis[{axis}].RelativePositions[{slot}].Run", $"Axis.st_AxisD[{axis}].abRelOn[{slot}]", PlcAccess.Write) &&
                  CanWrite($"Axis[{axis}].st_Action.b_Abs_On[{slot}]", $"Axis.st_AxisD[{axis}].abAbsOn[{slot}]", PlcAccess.Read) &&
                  CanWrite($"Axis[{axis}].st_Action.b_Rel_On[{slot}]", $"Axis.st_AxisD[{axis}].abRelOn[{slot}]", PlcAccess.Read) &&
                  CanWrite($"Axis[{axis}].st_Parameter.i_Abs_Pos[{slot}]", $"Axis.st_AxisP[{axis}].alrAbsPos[{slot}]", PlcAccess.ReadWrite) &&
                  CanWrite($"Axis[{axis}].Positions[{slot}].Speed", $"Axis.st_AxisP[{axis}].alrAbsVel[{slot}]", PlcAccess.ReadWrite) &&
                  CanWrite($"Axis[{axis}].st_Parameter.i_Rel_Pos[{slot}]", $"Axis.st_AxisP[{axis}].alrRelPos[{slot}]", PlcAccess.ReadWrite))),
            "absolute and relative positions across all 32 axes address individual slots 0 through 29");

        Check(Enumerable.Range(0, 32).All(index =>
                  CanWrite($"CYL[{index}].Alarm", $"Cylinder.st_CylinderD[{index}].bAlarm", PlcAccess.Read) &&
                  CanWrite($"CYL[{index}].AlarmCode", $"Cylinder.st_CylinderD[{index}].nCode", PlcAccess.Read) &&
                  CanWrite($"CYL[{index}].PlcState", $"Cylinder.st_CylinderD[{index}].nState", PlcAccess.Read) &&
                  CanWrite($"CYL[{index}].ActionCount", $"Cylinder.st_CylinderD[{index}].diActTimes", PlcAccess.Read) &&
                  CanWrite($"CYL[{index}].Extend.Output", $"Cylinder.st_CylinderD[{index}].bOutExt", PlcAccess.Read) &&
                  CanWrite($"CYL[{index}].Retract.Output", $"Cylinder.st_CylinderD[{index}].bOutRet", PlcAccess.Read)),
            "all cylinders map PLC alarms, state, coil outputs and action count as read-only");

        (string Key, string Member, object Initial, string Input, object Expected)[] cases =
        [
            ("Axis[0].st_Parameter.i_Jog_Vel", "Axis.st_AxisP[0].lrJogVel", 1d, "9.25", 9.25d),
            ("Axis[0].Request.Enable", "Axis.st_AxisD[0].bPowerExecute", false, "True", true),
            ("Axis[0].Request.Home", "Axis.st_AxisD[0].bHomeOn", false, "True", true),
            ("Axis[0].Request.Stop", "Axis.st_AxisD[0].bStopExecute", false, "True", true),
            ("Axis[0].Request.ResetFault", "Axis.st_AxisD[0].bResetExecute", false, "True", true),
            ("Axis[0].Request.ResetFault", "Axis.st_AxisD[0].bResetExecute", false, "False", false),
            ("Axis[0].Request.JogNegative", "Axis.st_AxisD[0].bBackwardOn", true, "False", false),
            ("Axis[0].Request.JogPositive", "Axis.st_AxisD[0].bForwardOn", false, "True", true),
            ("Axis[0].Request.JogPositive", "Axis.st_AxisD[0].bForwardOn", false, "False", false),
            ("Axis[0].Positions[29].Run", "Axis.st_AxisD[0].abAbsOn[29]", false, "True", true),
            ("Axis[0].RelativePositions[29].Run", "Axis.st_AxisD[0].abRelOn[29]", false, "True", true),
            ("Axis[0].Positions[29].Speed", "Axis.st_AxisP[0].alrAbsVel[29]", 1d, "8", 8d),
            ("CYL[0].Parameters.Retract.ArrivalDelay", "Cylinder.st_CylinderP[0].tRetTimeAt", 100, "120", 120),
            ("CYL[0].Request.Retract", "Cylinder.st_CylinderD[0].bRetCmd", true, "False", false),
            ("CYL[0].Request.Extend", "Cylinder.st_CylinderD[0].bExtCmd", false, "True", true),
            ("CYL[0].Request.Extend", "Cylinder.st_CylinderD[0].bExtCmd", false, "False", false),
            ("CYL[0].Request.Retract", "Cylinder.st_CylinderD[0].bRetCmd", true, "True", true),
            ("CYL[0].ResetFault", "Cylinder.st_CylinderD[0].bReset", false, "True", true),
            ("CYL[0].Parameters.SingleAct", "Cylinder.st_CylinderP[0].bSingleAct", false, "True", true),
            ("CYL[0].Parameters.VirtualSensor", "Cylinder.st_CylinderP[0].bVirtualSensor", false, "True", true),
            ("CYL[0].Parameters.Extend.SimulationTime", "Cylinder.st_CylinderP[0].tSimExtTime", 500, "650", 650),
            ("CYL[0].Parameters.Retract.SimulationTime", "Cylinder.st_CylinderP[0].tSimRetTime", 500, "900", 900)
        ];
        var componentNodes = cases.DistinctBy(item => item.Member)
            .ToDictionary(item => prefix + item.Member, item => item.Initial);
        const string adjacent = prefix + "Axis.st_AxisD[0].abAbsOn[28]";
        componentNodes.Add(adjacent, false);
        Check(points["CYL[0].Parameters.Retract.ArrivalDelay"].DataType == PlcDataType.Int32,
            "cylinder timing retains its native Int32 type and configured engineering range");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var server = new LoopbackOpcUa(port, false, false, false, null, componentNodes);
        await server.ConnectAsync();
        await using var client = new OpcUaPlcClientFactory().Create(new OpcUaConnectionOptions
        {
            DeviceId = "PLC01",
            EndpointUrl = server.Endpoint
        });
        await client.ConnectAsync();
        foreach (var item in cases)
        {
            var binding = points[item.Key];
            var address = (OpcUaBindingAddress)binding.Address;
            Check(binding.Access.HasFlag(PlcAccess.Write) && address.NodeIdentifier == "s=" + prefix + item.Member &&
                  address.ArrayIndex is null && address.ArrayColumn is null, item.Key + " resolves to the expected scalar");
            var point = new PlcPoint(item.Key, item.Key, new OpcUaAddress(LoopbackOpcUa.AddressSpace,
                address.NodeIdentifier, address.ArrayIndex, address.ArrayColumn), item.Expected.GetType());
            var value = PlcWriteValueConverter.ConvertValue(binding, item.Input);
            var written = await client.WriteAsync(new PlcWriteRequest(point, value));
            var observed = (await client.ReadBatchAsync([point])).Results.Single();
            Check(written.Success && observed.Success && Equals(observed.Value, item.Expected),
                item.Key + " OPC UA write and readback");
        }
        var adjacentPoint = new PlcPoint("adjacent", "adjacent",
            new OpcUaAddress(LoopbackOpcUa.AddressSpace, "s=" + adjacent), typeof(bool));
        var adjacentRead = (await client.ReadBatchAsync([adjacentPoint])).Results.Single();
        Check(adjacentRead.Success && adjacentRead.Value is false, "writing slot 29 leaves adjacent slot 28 untouched");
        Check(server.Nodes.ParameterWrites().SequenceEqual(cases.Select(item => (prefix + item.Member, item.Expected))) &&
              server.Nodes.WriteTrace().Rejected == 0, "the loopback server received only the expected scalar writes in order");
        return 0;
    }

    private static void VerifyV22MatrixRead()
    {
        var node = new NodeId("hourCounts", 1);
        var hardware = typeof(OpcUaPlcClient);
        var targetType = hardware.Assembly.GetType("Company.Hardware.PLC.OpcUa.Internal.OpcUaReadTarget", throwOnError: true)!;
        var build = targetType.GetMethod("Build", BindingFlags.NonPublic | BindingFlags.Static)!;
        (NodeId Node, int? Index, int? Column, int Input)[] points =
            [(node, 2, 3, 0), (node, 2, 4, 1), (node, 3, 4, 2), (node, 5, null, 3)];
        var targets = ((System.Collections.IEnumerable)build.Invoke(null, [points])!).Cast<object>();
        var toRead = targetType.GetMethod("ToReadValue", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Check(targets.Select(target => ((ReadValueId)toRead.Invoke(target, null)!).IndexRange)
                .SequenceEqual(["2,3:4", "3,4", "5"]),
            "OPC UA batch groups consecutive columns within a row and preserves legacy vector ranges");
        var point = new PlcPoint("hour", "hour", new OpcUaAddress("urn:test", "s=hourCounts", 2, 4), typeof(uint));
        var makeRead = hardware.GetMethod("MakeRead", BindingFlags.NonPublic | BindingFlags.Static)!;
        var matrixSlice = new DataValue(new Variant(new uint[,] { { 17, 23 } }));
        var vectorSlice = new DataValue(new Variant(new uint[] { 17, 23 }));
        var read = (PlcReadResult)makeRead.Invoke(null, [point, matrixSlice, 1, 2, true])!;
        var bad = (PlcReadResult)makeRead.Invoke(null, [point, vectorSlice, 1, 2, true])!;
        Check(read.Value is uint value && value == 23 && bad.Error is not null,
            "OPC UA matrix slice returns the requested column and rejects a mismatched response rank");
    }

    private static async Task VerifyV22Capacity(PlcBindingConfiguration config)
    {
        const string device = "PLC01";
        const string group = "BG.Production";
        var enabled = config with
        {
            Devices = config.Devices.Select(d => d.Id == device
                ? d with { Enabled = true, SecurityMode = "None", SecurityPolicy = "None" }
                : d).ToArray()
        };
        var validate = typeof(PlcBindingValidator).GetMethod("Validate", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var diagnostics = (IEnumerable<PlcConfigurationDiagnostic>)validate.Invoke(new PlcBindingValidator(), [enabled])!;
        var errors = diagnostics.Where(d => d.Severity == PlcDiagnosticSeverity.Error).ToArray();
        if (errors.Length > 0) Console.Error.WriteLine(string.Join(Environment.NewLine, errors.AsEnumerable()));
        Check(errors.Length == 0, "read-only V2.2 points pass strict validation with the test device enabled in memory");
        var provider = new FixtureBindingProvider(enabled);
        var resolver = new CapacityBindingResolver();
        var state = new CapacityAcquisitionState(resolver, new CapacitySnapshotBuilder(), provider);
        var service = new ProductionCapacityService(provider, null!, resolver, state);
        var bindings = enabled.ActiveVariables.Where(point => point.AcquisitionGroup == group)
            .ToDictionary(point => new PlcVariableKey(point.Protocol, point.DeviceId, point.LogicalId));
        var stamp = enabled.Version + ":" + enabled.FileSha256;
        var now = DateTimeOffset.UtcNow;
        var start = ProductionCapacityCalendar.Window(ProductionCapacityCalendar.CurrentProductionDate(now.UtcDateTime));
        bool night = now.UtcDateTime >= start.NightStartUtc;
        var firstStart = night ? start.NightStartUtc : start.StartUtc;

        DateTime WallTime(DateTime utc) =>
            DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(utc, ProductionCapacityCalendar.Zone), DateTimeKind.Utc);
        object Value(PlcVariableBinding binding, bool rollShift)
        {
            var address = (OpcUaBindingAddress)binding.Address;
            if (address.ArrayIndex is not { } shift)
            {
                int comma = address.NodeIdentifier.LastIndexOf(',');
                var leafHour = int.Parse(address.NodeIdentifier.AsSpan(comma + 1, address.NodeIdentifier.Length - comma - 2));
                return (uint)(leafHour + 1);
            }
            var shiftStart = firstStart.AddHours(-12 * shift);
            if (address.NodeIdentifier.EndsWith(".adtShiftStart", StringComparison.Ordinal))
                return WallTime(shiftStart.AddHours(rollShift ? 12 : 0));
            if (address.NodeIdentifier.EndsWith(".adtShiftEnd", StringComparison.Ordinal))
                return WallTime(shiftStart.AddHours(12));
            if (address.NodeIdentifier.EndsWith(".aeShift", StringComparison.Ordinal))
                return (short)((night != (shift % 2 == 1)) ? 10 : 0);
            return address.ArrayColumn is { } hour ? (uint)(hour + 1) : 78u;
        }

        Task Observe(DateTimeOffset at, IEnumerable<PlcVariableKey> keys, bool rollShift = false) =>
            service.OnFrameAsync(new(device, group, stamp, 1, at.AddMilliseconds(-10), at,
                keys.Select(key => new PlcVariableSnapshot
                {
                    Key = key, RawValue = Value(bindings[key], rollShift), State = PlcValueState.Valid,
                    Quality = PlcObservationQuality.Good, LastAttemptAt = at, ConnectionEpoch = 1, ConfigurationVersion = stamp
                }).ToArray(), null), CancellationToken.None);

        await Observe(now, bindings.Keys);
        Check(service.GetSnapshot(device).State == ProductionCapacityState.Checking, "new production cache waits for two observations");
        await Observe(now.AddMilliseconds(100), bindings.Keys);
        var snapshot = service.GetSnapshot(device);
        Check(snapshot.State == ProductionCapacityState.Ready && snapshot.Shifts.Count == 14 &&
              snapshot.Shifts.Single(shift => shift.Slot == 13).Hours[11].Quantity == 12 &&
              snapshot.Shifts.Single(shift => shift.Slot == 0).Hours[11].EndUtc == firstStart.AddHours(12),
            "14 shifts and 168 hour intervals project from the PLC arrays");
        var selected = state.Select(device, bindings.Keys, now.AddMilliseconds(200));
        Check(selected.Any(key => key.LogicalId == "Capacity[0].Shift[0].Start") &&
              selected.All(key => bindings.ContainsKey(key)),
            "incremental reads verify the shift start and request only exported fields");
        await Observe(now.AddMilliseconds(200), selected, rollShift: true);
        Check(service.GetSnapshot(device).State == ProductionCapacityState.Stale, "sliding PLC shift slots force a fresh full observation");
    }

    private sealed class FixtureBindingProvider(PlcBindingConfiguration config) : IPlcBindingConfigProvider
    {
        public PlcBindingConfiguration Current => config;
        public PlcConfigurationLoadResult? LastLoadResult => null;
        public Task<PlcConfigurationLoadResult> LoadAsync(string? filePath = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PlcConfigurationLoadResult(config.FilePath, config, []));
    }
}
