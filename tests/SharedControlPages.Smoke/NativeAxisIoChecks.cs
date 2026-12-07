using Company.FlyScan.Runtime;
using Company.Hmi.Contracts;
using Company.Hmi.Presentation;
using Inovance.InoMotionCotrollerShop.InoServiceContract.EtherCATConfigApi;
using System.Windows.Controls;

internal static partial class Program
{
    private static async Task VerifyNativeAxesIoAsync(Company.FlyScan.Shell.MainWindow window, MockInovance sdk,
        Action<bool> authorize, Func<Func<bool>, Task> until)
    {
        var pages = (TabControl)window.FindName("Pages");
        var parameters = (TabControl)window.FindName("ParameterPages");
        var view = (AxisParameterView)window.FindName("AxisPage");
        var model = (FlyScanAxisPage)view.DataContext;
        var ioView = (IoMonitorView)window.FindName("IoPage");
        var io = (IIoMonitor)ioView.DataContext;
        void ShowAxes()
        {
            pages.SelectedItem = window.FindName("ParametersTab");
            parameters.SelectedItem = window.FindName("AxisTab");
        }
        Button ButtonFor(string label) => Walk<Button>(view).Single(button => button.IsVisible && Equals(button.Content, label));

        ShowAxes();
        await until(() => model.ActualPosition.Value == "0");
        Check(model.Components.Select(item => item.Axis.HardwareAxis).SequenceEqual(new[] { 0, 1 }) &&
            model.SelectedDevice.Name.Contains("汇川") && model.AbsolutePositions.Count == 0 && sdk.Opens == 1,
            "the common axis page uses both hardware mappings from the existing cylinder session");
        Check(!ButtonFor("使能").IsEnabled && model.MotorState.BooleanValue == false,
            "the native axis feedback is readable without Windows operation authorization");

        sdk.Inputs[0] = 0;
        authorize(true);
        await Task.Delay(150);
        await model.OperateAsync("Enable");
        Check(!model.CanOperate && sdk.AxisStatus.All(state => (state & ImcApi.AX_SVON_BIT) == 0),
            "an authorized account without the physical manual-debug DI cannot enable an axis");
        sdk.Inputs[0] = 1 << 11;
        await until(() => ButtonFor("使能").IsEnabled);
        Check(!ButtonFor("报警复位").IsEnabled && model.SupportsHoming, "the native page exposes only supported manual axis actions");

        for (int axis = 0; axis < 2; axis++)
        {
            model.SelectedComponent = model.Components[axis];
            int actual = axis;
            Click(view, "使能");
            await until(() => model.MotorState.BooleanValue == true);
            Check((sdk.AxisStatus[actual] & ImcApi.AX_SVON_BIT) != 0, $"axis {axis} enable is confirmed by the matching SDK status");
            Click(view, "回原点");
            await until(() => Volatile.Read(ref sdk.HomingStatus[actual]) == ImcApi.HOME_IN_PROGRESS);
            Check(model.HomeState.BooleanValue != true, $"axis {axis} home request does not imply completion");
            Volatile.Write(ref sdk.HomingStatus[actual], ImcApi.HOME_SUCESS);
            await until(() => model.HomeState.BooleanValue == true && model.ActualPosition.Value == "0");
            Check(true, $"axis {axis} reaches home only after controller feedback");

            int stops = Volatile.Read(ref sdk.Stops[actual]);
            int other = 1 - actual;
            int otherStops = Volatile.Read(ref sdk.Stops[other]);
            await model.PressMomentaryAsync(axis == 0 ? "Positive" : "Negative");
            await until(() => model.ActualVelocity.Value != "0");
            Check(Math.Sign(Volatile.Read(ref sdk.Velocity[actual])) == (axis == 0 ? 1 : -1) &&
                Volatile.Read(ref sdk.Velocity[other]) == 0, $"axis {axis} jog affects the mapped axis and direction only");
            if (axis == 0) await model.ReleaseJogAsync();
            else Click(view, "停止");
            await until(() => model.ActualVelocity.Value == "0" && Volatile.Read(ref sdk.Stops[actual]) > stops);
            await model.ReleaseJogAsync();
            Check(Volatile.Read(ref sdk.Stops[other]) == otherStops, $"axis {axis} stop leaves the other axis untouched");
        }

        await model.PressMomentaryAsync("Negative");
        await until(() => Volatile.Read(ref sdk.Velocity[1]) < 0);
        sdk.Inputs[0] = 0;
        await until(() => !model.CanOperate && Volatile.Read(ref sdk.Velocity[1]) == 0);
        Check(true, "revoking physical permission stops a held native jog and locks the axis page");
        await model.ReleaseJogAsync();

        pages.SelectedItem = window.FindName("IoTab");
        sdk.Inputs[3] = 1 << 15;
        sdk.Outputs[3] = 1 << 12;
        await Idle();
        io.SelectedGroup = "3";
        await until(() => io.Items.Any(signal => signal.LogicalId == "IO.DI[3].15" && signal.Value == true));
        Check(io is NativeIoMonitor && io.Devices.Single().Contains("汇川") && io.Groups.Count == 4 &&
            io.Items.Count == 16 && io.Items[0].Value == false, "the common IO page reads actual bank values, including input bit 15");
        io.SelectedSignalType = "DO";
        await until(() => io.Items.Any(signal => signal.LogicalId == "IO.DO[3].12" && signal.Value == true));
        Check(io.ReadOnlyNotice.Contains("只读"), "DO readback stays read-only even for an authorized operator");
        sdk.Operational = false;
        await until(() => io.Items.Count == 16 && io.Items.All(signal => signal.Value is null));
        Check(io.Items[12].LastValueText == bool.TrueString, "bus loss shows unknown current DO and preserves the last known value");
        sdk.Outputs[3] = 0;
        sdk.Operational = true;
        await until(() => io.Items.Any(signal => signal.LogicalId == "IO.DO[3].12" && signal.Value == false));
        Check(sdk.Opens == 1, "IO recovers without creating a second control-card session");

        sdk.Inputs[0] = 1 << 11;
        ShowAxes();
        await until(() => model.CanOperate && model.ActualVelocity.Value == "0");
        await Task.WhenAll(model.PressMomentaryAsync("Negative"), model.ReleaseJogAsync());
        await until(() => model.ActualVelocity.Value == "0" && Volatile.Read(ref sdk.Velocity[1]) == 0);
        Check(true, "a rapid press and release cannot leave a queued jog running");
        // Leave a complete polling window after the release before requesting the next held action.
        await Task.Delay(150);
        await model.PressMomentaryAsync("Negative");
        await until(() => Volatile.Read(ref sdk.Velocity[1]) < 0);
        pages.SelectedItem = window.FindName("IoTab");
        await until(() => Volatile.Read(ref sdk.Velocity[1]) == 0);
        Check(true, "leaving the common axis page releases the original held jog");
    }
}
