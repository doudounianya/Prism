using Company.FlyScan.Device;
using Company.FlyScan.Runtime;
using Company.Hardware.ControlCard;
using Company.Hardware.ControlCard.None;
using Company.Hmi.Presentation;
using Company.Platform.Shared.Login;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

internal static partial class Program
{
    private static void VerifyCylinderInputDebounce()
    {
        var clock = new CylinderTestClock();
        var driver = NoneControlCard.CreateForSimulation(clock);
        using var device = new FlyScanDeviceService(driver, new MotionConfiguration
        {
            Enabled = true, AllowNativeHardware = false, InputBankCount = 1, OutputBankCount = 1
        });
        var block = device.CreateCylinder(new(0, 0, 1, 0, 1), new(new(50, 300, 200), new(50, 300, 200), false), clock);
        block.Tick(connected: true, allowMotion: true);
        Check(block.TryStart(CylinderDirection.Extend), "device function block accepts a valid cylinder request");
        Step(10, true);
        Step(30, false);
        Step(40, true);
        Step(89, true);
        Check(block.Feedback is { Command: CylinderDirection.Extend, Reached: null },
            "a brief DI pulse resets the continuous arrival timer");
        Step(90, true);
        Check(block.Feedback is { Reached: CylinderDirection.Extend, ExtendOutput: false, RetractOutput: false },
            "the cylinder confirms only after the full arrival delay");

        Check(driver.SetSimulatedInput(0, 0, true), "fixture injects the conflicting end limit");
        block.Tick(connected: true, allowMotion: true);
        Check(block.Feedback.Alarm == CylinderAlarm.ConflictingInputs && !block.TryReset() &&
            !block.TryStart(CylinderDirection.Retract), "conflicting limits prevent cylinder movement and reset");

        void Step(int time, bool input)
        {
            clock.Elapsed = TimeSpan.FromMilliseconds(time);
            driver.SetSimulatedInput(0, 1, input);
            block.Tick(connected: true, allowMotion: true);
        }
    }

    private static async Task VerifyCylinderSettings(SimulatedMachine machine, SimulatedCylinderPage model, string journal)
    {
        var directory = Path.GetDirectoryName(journal)!;
        var settings = Path.Combine(directory, "cylinder-settings.json");
        var motion = Path.Combine(AppContext.BaseDirectory, "Config", "FlyScan.13Axes.json");
        var entry = model.BeginEntry(model.Options.VirtualSensor)!;
        await entry.CommitAsync("True");
        Check(model.OperationMessage == "仿真气缸参数已保存。" && File.Exists(settings),
            "an authorized cylinder edit is saved to the simulation profile");

        var saved = File.ReadAllBytes(settings);
        var stale = model.BeginEntry(model.Extend.AlarmDelay)!;
        machine.SelectRole(UserRole.Operator);
        await stale.CommitAsync("600");
        Check(saved.SequenceEqual(File.ReadAllBytes(settings)) && machine.ReadCylinderSettings(1).Extend.Timeout == 350,
            "a stale parameter edit leaves both active and saved cylinder settings intact");
        machine.SelectRole(UserRole.Administrator);

        using (var reopened = new SimulatedMachine(motion, settings))
            Check(reopened.ReadCylinderSettings(1) == machine.ReadCylinderSettings(1) &&
                reopened.ReadCylinderSettings(1).VirtualSensor && reopened.ReadCylinder(1).ActionCount == 0 &&
                reopened.ReadCylinder(1) is { Command: null, RetractOutput: false, ExtendOutput: false },
                "a restarted simulator restores cylinder parameters without resuming motion");

        var invalidSettings = Path.Combine(directory, "invalid-cylinder-settings.json");
        const string invalid = """
            {"retract":{"arrivalDelay":50,"timeout":30,"simulationTime":200},
             "extend":{"arrivalDelay":50,"timeout":800,"simulationTime":200},"virtualSensor":true}
            """;
        File.WriteAllText(invalidSettings, invalid);
        using (var invalidBoot = new SimulatedMachine(motion, invalidSettings))
        using (var invalidPage = new SimulatedCylinderPage(invalidBoot))
            Check(invalidPage.OperationMessage.Contains("参数读取失败") &&
                invalidBoot.ReadCylinderSettings(1) is { VirtualSensor: false, Retract.Timeout: 800 } &&
                File.ReadAllText(invalidSettings) == invalid,
                "an invalid cylinder profile reports fallback and leaves the original file available");

        var blockedSettings = Path.Combine(directory, "blocked-cylinder-settings.json");
        Directory.CreateDirectory(blockedSettings);
        using var blocked = new SimulatedMachine(motion, blockedSettings);
        using var blockedPage = new SimulatedCylinderPage(blocked);
        blocked.SelectRole(UserRole.Administrator);
        blocked.SetFeedback(0, 30);
        await blockedPage.SetViewVisibleAsync(true);
        await blockedPage.BeginEntry(blockedPage.Extend.AlarmDelay)!.CommitAsync("900");
        Check(blockedPage.OperationMessage.Contains("参数保存失败") &&
            blocked.ReadCylinderSettings(1).Extend.Timeout == 800 && Directory.Exists(blockedSettings),
            "a cylinder save failure keeps the active parameters and preserves the blocked destination");
    }

    private sealed class CylinderTestClock : TimeProvider
    {
        internal TimeSpan Elapsed { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Elapsed.Ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + Elapsed;
    }

    private static async Task VerifyCylinder(Window window, CylinderParameterView view, string journal)
    {
        VerifyCylinderInputDebounce();
        var machine = ((Company.FlyScan.Shell.MainWindow)window).Machine;
        var model = (SimulatedCylinderPage)view.DataContext;
        Button ButtonFor(string text) => Walk<Button>(view).Single(button => button.IsVisible && Equals(button.Content, text));
        bool OutputsOff() => machine.ReadCylinder(1) is { RetractOutput: false, ExtendOutput: false };
        var pages = (TabControl)window.FindName("Pages");
        var parameterTab = (TabItem)window.FindName("ParametersTab");
        var alarmsTab = (TabItem)window.FindName("AlarmsTab");

        machine.SelectRole(UserRole.Operator);
        await Idle();
        Check(model.Components.Count == 2 && model.Retract.Sensor.DisplayBooleanValue == true &&
            !ButtonFor("伸出").IsEnabled && model.BeginEntry(model.Extend.AlarmDelay) is null,
            "FlyScan cylinder feedback is readable while an operator cannot control or edit it");
        await model.OperateAsync("Extend");
        Check(OutputsOff() && machine.ReadCylinder(1).ActionCount == 0, "unauthorized cylinder request leaves both coils off");

        machine.SelectRole(UserRole.Administrator);
        await Idle();
        Check(view.FeedbackTitle == "上位机气缸反馈" && model.CanUseControls && ButtonFor("伸出").IsEnabled &&
            Walk<DataGrid>(view).Single().Items.Count == 2, "the shared cylinder page is bound to host feedback and two directions");

        Click(view, "伸出");
        await Wait(() => machine.ReadCylinder(1) is { Command: CylinderDirection.Extend, ExtendOutput: true, RetractOutput: false },
            "the Extend button energizes only the extend coil");
        await model.OperateAsync("Retract");
        Check(machine.ReadCylinder(1) is { Command: CylinderDirection.Extend, ExtendOutput: true, RetractOutput: false },
            "the opposite request does not energize its coil during a stroke");
        await Wait(() => model.Extend.Sensor.DisplayBooleanValue == true && model.Extend.Complete.DisplayBooleanValue == true &&
            model.CurrentState == "已伸出" && OutputsOff(), "physical extend DI confirms arrival and turns both coils off");

        Click(view, "缩回");
        await Wait(() => machine.ReadCylinder(1) is { Command: CylinderDirection.Retract, RetractOutput: true, ExtendOutput: false },
            "the Retract button energizes only the retract coil");
        await Wait(() => model.Retract.Sensor.DisplayBooleanValue == true && model.Retract.Complete.DisplayBooleanValue == true &&
            model.CurrentState == "已缩回" && OutputsOff() && machine.ReadCylinder(1).ActionCount == 2,
            "physical retract DI confirms arrival and both completed strokes are counted");

        SetPhysicalInputs(false);
        await SetVirtualSensor(true);
        Click(view, "伸出");
        await Wait(() => model.CurrentState == "已伸出（模拟）" &&
            model.Extend.Sensor.DisplayBooleanValue == false && model.Extend.Complete.DisplayBooleanValue == true && OutputsOff(),
            "virtual timing confirms arrival while the raw physical input remains off");

        await SetVirtualSensor(false);
        var timeout = model.BeginEntry(model.Extend.AlarmDelay)!;
        Check(timeout.Validate("30") is not null && timeout.Validate("350") is null, "cylinder parameter entry validates the arrival and timeout relationship");
        await timeout.CommitAsync("350");
        Click(view, "伸出");
        await Wait(() => machine.ReadCylinder(1).Alarm == CylinderAlarm.ExtendTimeout && OutputsOff() &&
            model.Extend.Alarm.DisplayBooleanValue == true && model.Extend.Complete.DisplayBooleanValue == false,
            "missing physical feedback latches extend timeout and deenergizes both coils");
        await model.OperateAsync("Retract");
        Check(OutputsOff(), "a latched timeout prevents a new direction request");

        pages.SelectedItem = alarmsTab;
        var alarms = (TabControl)window.FindName("AlarmPages");
        alarms.SelectedItem = (TabItem)window.FindName("RealtimeTab");
        var realtime = (RealtimeAlarmView)window.FindName("RealtimePage");
        await Wait(() => Walk<DataGrid>(realtime).Single().Items.Cast<object>().Any(row =>
            row.GetType().GetProperty("Alarm")?.GetValue(row)?.ToString() == "CYLINDER"),
            "cylinder timeout reaches FlyScan real-time alarm monitoring");
        pages.SelectedItem = parameterTab;
        await Idle();
        Click(view, "报警复位");
        await Wait(() => machine.ReadCylinder(1).Alarm == CylinderAlarm.None && OutputsOff(),
            "acknowledging a cylinder timeout clears the alarm without retrying motion");

        var retractTimeout = model.BeginEntry(model.Retract.AlarmDelay)!;
        await retractTimeout.CommitAsync("350");
        Click(view, "缩回");
        await Wait(() => machine.ReadCylinder(1).Alarm == CylinderAlarm.RetractTimeout && OutputsOff() &&
            model.Retract.Alarm.DisplayBooleanValue == true, "the retract stroke has its own timeout feedback");
        Click(view, "报警复位");
        await Wait(() => machine.ReadCylinder(1).Alarm == CylinderAlarm.None, "retract timeout can be reset");

        Click(view, "伸出");
        await Wait(() => machine.ReadCylinder(1).Command == CylinderDirection.Extend, "the cylinder accepts a fresh stroke after reset");
        machine.SelectRole(UserRole.Operator);
        Check(OutputsOff() && machine.ReadCylinder(1).Command is null && !model.CanUseControls,
            "losing the authorized role aborts the pending cylinder request");
        machine.SelectRole(UserRole.Administrator);
        Click(view, "伸出");
        await Wait(() => machine.ReadCylinder(1).Command == CylinderDirection.Extend, "starts a cylinder stroke for the disconnect check");
        machine.SetCardConnected(false);
        Check(!model.CanUseControls && machine.ReadCylinder(1) is { Alarm: CylinderAlarm.FeedbackLost, Ready: false, Command: null },
            "disconnect invalidates feedback and aborts the cylinder request");
        machine.SetCardConnected(true);
        Check(OutputsOff() && machine.ReadCylinder(1).Alarm == CylinderAlarm.FeedbackLost,
            "reconnect clears output readback and requires an explicit alarm reset");
        Click(view, "报警复位");
        await Wait(() => machine.ReadCylinder(1).Alarm == CylinderAlarm.None, "connection loss is reset only after feedback returns");
        SetPhysicalInputs(true);
        await VerifyCylinderSettings(machine, model, journal);
        await VerifyIndependentCylinders(window, view, journal);

        void SetPhysicalInputs(bool value)
        {
            var @switch = (CheckBox)window.FindName("CylinderSensorSimulation");
            @switch.SetCurrentValue(ToggleButton.IsCheckedProperty, value);
            @switch.GetBindingExpression(ToggleButton.IsCheckedProperty)!.UpdateSource();
        }

        async Task SetVirtualSensor(bool enabled)
        {
            var button = Walk<Button>(view).Single(item =>
                item.DataContext is SimulatedCylinderPage.ValueField { Key: SimulatedCylinderPage.EditKey.VirtualSensor });
            await Wait(() => button.IsEnabled, "authorized virtual-sensor setting is editable");
            var complete = window.Dispatcher.InvokeAsync(async () =>
            {
                ParameterEntryDialog? dialog = null;
                await Wait(() => (dialog = Application.Current.Windows.OfType<ParameterEntryDialog>()
                    .SingleOrDefault(item => item.IsVisible)) is not null, "the common boolean parameter dialog opens");
                ((ComboBox)dialog!.FindName("BooleanChoice")).SelectedValue = enabled.ToString();
                Click(dialog, "确定");
            }, DispatcherPriority.Background).Task.Unwrap();
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
            await complete;
            await Wait(() => machine.ReadCylinderSettings(1).VirtualSensor == enabled, "the common editor commits the virtual sensor setting");
        }
    }
}
