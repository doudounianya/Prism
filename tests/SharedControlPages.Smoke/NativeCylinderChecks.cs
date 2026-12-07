using Company.FlyScan.Inovance;
using Company.FlyScan.Runtime;
using Company.Hardware.ControlCard;
using Company.Hardware.ControlCard.INOVANCE;
using Company.Hmi.Presentation;
using Company.Platform.Shared.Login;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal static partial class Program
{
    private static int RunNativeCylinderPage(string directory)
    {
        var configDirectory = Path.Combine(directory, "Config");
        Directory.CreateDirectory(configDirectory);
        Check(!CylinderBackendConfiguration.Load(configDirectory).IsNative, "missing backend configuration selects simulation");
        var mapping = Path.Combine(configDirectory, "FlyScan.Cylinders.json");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Config", "FlyScan.Cylinders.json"), mapping);
        const string motionFile = "FlyScan.CylinderMotion.local.json";
        const string operatorSid = "S-1-5-21-100-200-300-1200";
        var profile = new MotionConfiguration
        {
            Enabled = true, AllowNativeHardware = true, InputBankCount = 4, OutputBankCount = 4,
            Axes =
            [
                new AxisConfiguration { Axis = AxisId.X, HardwareAxis = 0, Bus = MotionBusKind.EtherCAT, HomingMethod = 1 },
                new AxisConfiguration { Axis = AxisId.Y, HardwareAxis = 1, Bus = MotionBusKind.EtherCAT, HomingMethod = 1 }
            ],
            Coordinates = []
        };
        File.WriteAllText(Path.Combine(configDirectory, motionFile), MotionConfigurationFile.Serialize(profile));
        var backendPath = Path.Combine(configDirectory, CylinderBackendConfiguration.FileName);
        const string backend = """
            {
              "backend":"inovance",
              "cardNumber":0,
              "motionProfile":"FlyScan.CylinderMotion.local.json",
              "operatorGroupSid":"S-1-5-21-100-200-300-1200",
              "manualDebugInput":{"bank":0,"bit":11,"activeLevel":true},
              "enableAxisAndIo":true,
              "homingAxisUnitsPerSecondConfirmed":true
            }
            """;
        File.WriteAllText(backendPath, backend);
        var nativeConfig = CylinderBackendConfiguration.Load(configDirectory);
        Check(nativeConfig.IsNative && nativeConfig.Resolve(configDirectory).Permission.Bit == 11,
            "explicit backend configuration selects the Inovance mapping and manual-debug DI");
        var sdk = new MockInovance { AxisCount = 2 };
        var driver = new INOVANCEControlCard(sdk);
        var journal = Path.Combine(directory, "Simulation", "run.json");
        try
        {
            _ = new NativeFlyScanWorkbench(nativeConfig with { ManualDebugInput = new(2, 0, true) },
                configDirectory, mapping, Path.Combine(directory, "unused.json"), _ => true,
                (configuration, path, settings, _, _) => InovanceCylinders.Open(driver, configuration, path, settings, TimeProvider.System),
                action => action());
            throw new InvalidOperationException("a cylinder limit was accepted as the manual-debug permission");
        }
        catch (InvalidDataException)
        {
            Check(sdk.Opens == 0, "a cylinder feedback DI cannot be reused as the manual-debug permission");
        }

        sdk.Inputs[0] = 1 << 11;
        sdk.Inputs[2] = (1 << 0) | (1 << 6);
        int authorized = 0;
        int failure = 0;
        var app = new Company.FlyScan.Shell.App
        {
            CylinderConfigDirectory = configDirectory,
            SimulationJournalPath = journal,
            AuthorizeCylinderOperator = group => group.Value == operatorSid && Volatile.Read(ref authorized) == 1,
            OpenCylinderSession = (configuration, path, settings, _, unitsConfirmed) =>
            {
                var card = new INOVANCEControlCard(sdk);
                card.Options.HomingAxisUnitsPerSecondConfirmed = unitsConfirmed;
                return InovanceCylinders.Open(card, configuration, path, settings, TimeProvider.System);
            }
        };
        app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
        {
            var window = (Company.FlyScan.Shell.MainWindow)app.MainWindow!;
            try
            {
                var pages = (TabControl)window.FindName("Pages");
                var parameterTabs = (TabControl)window.FindName("ParameterPages");
                pages.SelectedItem = window.FindName("ParametersTab");
                parameterTabs.SelectedItem = window.FindName("CylinderTab");
                await Idle();
                var view = (CylinderParameterView)window.FindName("CylinderPage");
                var model = (FlyScanCylinderPage)view.DataContext;
                Button ButtonFor(string label) => Walk<Button>(view).Single(button => button.IsVisible && Equals(button.Content, label));

                Check(window.IsNativeCylinderWorkbench && sdk.Opens == 1 && model.Components.Count == 2 &&
                    model.SelectedDevice.Contains("汇川") && model.SensorSource.Contains("实际 DI") &&
                    window.Machine.Cylinders.Count == 0,
                    "the configured host binds the common cylinder page to the real driver composition");
                await Until(() => model.Retract.Sensor.DisplayBooleanValue == true);
                Check(!ButtonFor("伸出").IsEnabled && model.BeginEntry(model.Extend.AlarmDelay) is null,
                    "an unauthorized Windows account can read the real DI with action and edit controls disabled");
                window.Machine.SelectRole(UserRole.Administrator);
                window.Machine.SetFeedback(0, 30);
                await model.OperateAsync("Extend");
                await Idle();
                Check(!model.CanUseControls && !ButtonFor("伸出").IsEnabled && sdk.Outputs[2] == 0,
                    "simulation administrator and debug feedback cannot authorize native output");

                sdk.Inputs[0] = 0;
                Volatile.Write(ref authorized, 1);
                await Task.Delay(100);
                Check(!ButtonFor("报警复位").IsEnabled && model.BeginEntry(model.Extend.ArrivalDelay) is null,
                    "a Windows operator without the physical permission can still only view feedback");
                sdk.Inputs[0] = 1 << 11;
                await Until(() => ButtonFor("伸出").IsEnabled);
                Check(model.BeginEntry(model.Extend.AlarmDelay) is not null &&
                    model.BeginEntry(model.Options.VirtualSensor) is null && model.BeginEntry(model.Options.ExtendSimulationTime) is null,
                    "physical manual-debug and Windows authorization enable actual commands and timing edits only");

                await model.BeginEntry(model.Extend.AlarmDelay)!.CommitAsync("1200");
                var saved = Path.Combine(directory, "InovanceCylinders", "cylinder-settings.json");
                Check(File.Exists(saved) && model.Extend.AlarmDelay.Value == "1200" &&
                    !File.Exists(Path.Combine(directory, "Simulation", "cylinder-settings.json")),
                    "a native timing edit is saved separately from the simulation parameters");

                Click(view, "伸出");
                await Until(() => (sdk.Outputs[2] & 2) != 0);
                model.SelectedComponent = model.Components[1];
                Click(view, "伸出");
                await Until(() => (sdk.Outputs[3] & (1 << 9)) != 0);
                sdk.Inputs[2] = 1 << 1;
                await Until(() => model.PlcAlarmText == "伸出超时报警");
                Check(model.SelectedComponent.Number == 2 && model.Extend.Alarm.DisplayBooleanValue == true &&
                    sdk.Outputs[3] == 0, "the second cylinder times out in the common view and clears its own output");
                model.SelectedComponent = model.Components[0];
                Check(model.Extend.Sensor.DisplayBooleanValue == true && model.Extend.Complete.DisplayBooleanValue == true &&
                    model.PlcAlarmText == "无报警" && sdk.Outputs[2] == 0,
                    "the first cylinder retains confirmed DI arrival and its alarm remains independent");

                model.SelectedComponent = model.Components[1];
                Click(view, "报警复位");
                await Until(() => model.PlcAlarmText == "无报警");
                Click(view, "缩回");
                await Until(() => (sdk.Outputs[3] & (1 << 4)) != 0);
                sdk.Inputs[2] = (1 << 1) | (1 << 6);
                await Until(() => model.Retract.Complete.DisplayBooleanValue == true);
                Check(model.Retract.Sensor.DisplayBooleanValue == true && sdk.Outputs[3] == 0,
                    "the second cylinder retracts and confirms its own return DI");

                model.SelectedComponent = model.Components[0];
                var stale = model.BeginEntry(model.Extend.AlarmDelay)!;
                Click(view, "缩回");
                await Until(() => (sdk.Outputs[2] & 1) != 0);
                sdk.Inputs[0] = 0;
                await Until(() => !ButtonFor("缩回").IsEnabled && sdk.Outputs[2] == 0);
                await stale.CommitAsync("1500");
                Check(model.Extend.AlarmDelay.Value == "1200" && model.BeginEntry(model.Extend.AlarmDelay) is null,
                    "revoking manual-debug clears an active output and invalidates an already-open parameter entry");
                sdk.Inputs[0] = 1 << 11;
                await Until(() => ButtonFor("伸出").IsEnabled);
                Volatile.Write(ref authorized, 0);
                await Until(() => !ButtonFor("伸出").IsEnabled);
                Check(model.Extend.Sensor.DisplayBooleanValue == true && model.BeginEntry(model.Extend.AlarmDelay) is null,
                    "revoking account authorization restores read-only with the real sensor value visible");
                await VerifyNativeAxesIoAsync(window, sdk, allowed => Volatile.Write(ref authorized, allowed ? 1 : 0), Until);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                failure = 1;
            }
            finally { window.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        int result = app.Run();
        Check(sdk.Closes == 1 && sdk.Outputs.All(word => word == 0) && sdk.Velocity.All(value => value == 0),
            "closing the desktop confirms native axes stopped and coils OFF before releasing the one session");
        return failure == 0 ? result : failure;

        static async Task Until(Func<bool> condition)
        {
            var timeout = Stopwatch.StartNew();
            while (!condition())
            {
                if (timeout.Elapsed > TimeSpan.FromSeconds(6)) throw new TimeoutException("等待气缸页反馈超时。");
                await Task.Delay(20);
                await Idle();
            }
        }
    }
}
