using Company.FlyScan.Device;
using Company.FlyScan.Runtime;
using Company.Hmi.Presentation;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

internal static partial class Program
{
    private static async Task VerifyIndependentCylinders(Window window, CylinderParameterView view, string journal)
    {
        var machine = ((Company.FlyScan.Shell.MainWindow)window).Machine;
        var model = (SimulatedCylinderPage)view.DataContext;
        var first = model.Components.Single(item => item.Number == 1);
        var second = model.Components.Single(item => item.Number == 2);
        Check(second.Io.ExtendInput == new CylinderIoPoint(3, 7) && second.Io.ExtendOutput == new CylinderIoPoint(3, 9),
            "the packaged mapping loads the second cylinder's configured nonadjacent points");

        model.SelectedComponent = first;
        await model.BeginEntry(model.Options.VirtualSensor)!.CommitAsync("false");
        var stale = model.BeginEntry(model.Extend.AlarmDelay)!;
        Click(view, "❯");
        await Wait(() => model.SelectedComponent == second, "the common cylinder page selects the second configured cylinder");
        await stale.CommitAsync("950");
        Check(machine.ReadCylinderSettings(1).Extend.Timeout == 350 && machine.ReadCylinderSettings(2).Extend.Timeout == 800,
            "an editor opened for one cylinder cannot write into either device after selection changes");

        await model.BeginEntry(model.Extend.AlarmDelay)!.CommitAsync("900");
        Check(machine.ReadCylinderSettings(1).Extend.Timeout == 350 && machine.ReadCylinderSettings(2).Extend.Timeout == 900,
            "the second cylinder saves its own timeout without changing the first");
        model.SelectedComponent = first;
        await model.BeginEntry(model.Extend.AlarmDelay)!.CommitAsync("900");

        await model.OperateAsync("Extend");
        model.SelectedComponent = second;
        await model.OperateAsync("Extend");
        Check(machine.ReadCylinder(1) is { ExtendOutput: true, RetractOutput: false } &&
            machine.ReadCylinder(2) is { ExtendOutput: true, RetractOutput: false },
            "both cylinders can independently energize their configured outputs");
        await Wait(() => machine.ReadCylinder(1) is { Reached: CylinderDirection.Extend, ExtendOutput: false } &&
            machine.ReadCylinder(2) is { Reached: CylinderDirection.Extend, ExtendOutput: false },
            "both cylinders read back their own arrival and clear their outputs");

        model.SelectedComponent = first;
        model.SimulateSensors = false;
        Check(model.Retract.Sensor.DisplayBooleanValue == false && model.Extend.Sensor.DisplayBooleanValue == false &&
            machine.ReadCylinder(2) is { ExtendInput: true, Reached: CylinderDirection.Extend },
            "disabling one cylinder's feedback leaves the other cylinder's DI and arrival intact");
        await model.OperateAsync("Retract");
        await Wait(() => machine.ReadCylinder(1) is { Alarm: CylinderAlarm.RetractTimeout, RetractOutput: false, ExtendOutput: false },
            "the first cylinder times out on its own missing feedback");
        model.SelectedComponent = second;
        await model.OperateAsync("Retract");
        await Wait(() => machine.ReadCylinder(2) is { Reached: CylinderDirection.Retract, Alarm: CylinderAlarm.None } &&
            machine.ReadCylinder(1).Alarm == CylinderAlarm.RetractTimeout,
            "the second cylinder completes while the first cylinder's alarm remains latched");

        model.SimulateSensors = false;
        await model.OperateAsync("Extend");
        await Wait(() => machine.ReadCylinder(2).Alarm == CylinderAlarm.ExtendTimeout,
            "the second cylinder has its own timeout and direction");
        var pages = (TabControl)window.FindName("Pages");
        var alarmTab = (TabItem)window.FindName("AlarmsTab");
        var parameterTab = (TabItem)window.FindName("ParametersTab");
        var alarmPages = (TabControl)window.FindName("AlarmPages");
        alarmPages.SelectedItem = (TabItem)window.FindName("RealtimeTab");
        var live = (RealtimeAlarmView)window.FindName("RealtimePage");
        pages.SelectedItem = alarmTab;
        await Wait(() => AlarmVisible("CYLINDER") && AlarmVisible("CYLINDER.02"),
            "two cylinder alarms are reported under distinct stable identifiers");
        pages.SelectedItem = parameterTab;
        model.SelectedComponent = first;
        await model.OperateAsync("Reset");
        Check(machine.ReadCylinder(1).Alarm == CylinderAlarm.None && machine.ReadCylinder(2).Alarm == CylinderAlarm.ExtendTimeout,
            "resetting the first cylinder does not clear the second cylinder's alarm");
        pages.SelectedItem = alarmTab;
        await Wait(() => !AlarmVisible("CYLINDER") && AlarmVisible("CYLINDER.02"),
            "real-time alarm monitoring clears only the selected cylinder");
        pages.SelectedItem = parameterTab;
        model.SimulateSensors = true;
        model.SelectedComponent = second;
        await model.OperateAsync("Reset");
        model.SimulateSensors = true;
        await Wait(() => machine.ReadCylinder(2).Alarm == CylinderAlarm.None, "the second cylinder can be reset independently");

        var directory = Path.GetDirectoryName(journal)!;
        string config = Path.Combine(AppContext.BaseDirectory, "Config", "FlyScan.Cylinders.json");
        string motion = Path.Combine(AppContext.BaseDirectory, "Config", "FlyScan.13Axes.json");
        string settings = Path.Combine(directory, "cylinder-settings.json");
        using (var reopened = new SimulatedMachine(motion, settings, config))
            Check(reopened.ReadCylinderSettings(1) == machine.ReadCylinderSettings(1) &&
                reopened.ReadCylinderSettings(2) == machine.ReadCylinderSettings(2) &&
                File.Exists(Path.Combine(directory, "cylinder-settings.02.json")),
                "reopening restores settings by cylinder number");

        VerifyMappingValidation(directory, config, motion);
        model.SelectedComponent = first;

        bool AlarmVisible(string code) => Walk<DataGrid>(live).Single().Items.Cast<object>().Any(row =>
            row.GetType().GetProperty("Alarm")?.GetValue(row)?.ToString() == code);
    }

    private static void VerifyMappingValidation(string directory, string sample, string motion)
    {
        var source = JsonNode.Parse(File.ReadAllText(sample))!;
        string fixture = Path.Combine(directory, "cylinder-map-offline.json");
        ExpectInvalid("the mapping rejects shared DO points", cylinders =>
            cylinders[1]!["extendOutput"] = cylinders[0]!["extendOutput"]!.DeepClone());
        ExpectInvalid("the mapping rejects shared DI points", cylinders =>
            cylinders[1]!["extendInput"] = cylinders[0]!["extendInput"]!.DeepClone());
        ExpectInvalid("the mapping rejects the reserved general IO bank", cylinders =>
            cylinders[1]!["extendOutput"]!["bank"] = 1);
        ExpectInvalid("the mapping rejects bit 16", cylinders =>
            cylinders[1]!["extendInput"]!["bit"] = 16);
        ExpectInvalid("the mapping rejects repeated cylinder numbers", cylinders =>
            cylinders[1]!["number"] = 1);

        var relocated = source.DeepClone();
        relocated["cylinders"]![1]!["retractInput"]!["bank"] = 5;
        relocated["cylinders"]![1]!["retractInput"]!["bit"] = 12;
        File.WriteAllText(fixture, relocated.ToJsonString());
        using var machine = new SimulatedMachine(motion, cylinderMappingPath: fixture);
        Check(machine.Cylinders.Single(item => item.Number == 2).Io.RetractInput == new CylinderIoPoint(5, 12) &&
            machine.ReadCylinder(2).RetractInput == true,
            "an edited mapping is used by the simulator and expands the required IO bank count");

        void ExpectInvalid(string check, Action<JsonArray> change)
        {
            var copy = source.DeepClone();
            change(copy["cylinders"]!.AsArray());
            File.WriteAllText(fixture, copy.ToJsonString());
            try
            {
                using var unexpected = new SimulatedMachine(motion, cylinderMappingPath: fixture);
            }
            catch (InvalidDataException)
            {
                Check(true, check);
                return;
            }
            throw new InvalidOperationException(check);
        }
    }
}
