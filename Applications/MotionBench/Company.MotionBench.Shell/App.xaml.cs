using Company.Hardware.ControlCard;
using Company.Hardware.ControlCard.INOVANCE;
using Company.Hardware.ControlCard.None;
using Company.MotionBench.Runtime;
using Prism.Ioc;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

namespace Company.MotionBench.Shell;

public partial class App : PrismApplication
{
    protected override void RegisterTypes(IContainerRegistry registry)
    {
        bool native = Environment.GetCommandLineArgs().Contains("--inovance", StringComparer.OrdinalIgnoreCase);
        var directory = Path.Combine(AppContext.BaseDirectory, "Config");
        var profile = MotionConfigurationFile.Load(Path.Combine(directory,
            native ? "MotionBench.Motion.local.json" : "MotionBench.TwoAxis.json"));
        MotionControllerBase controller;
        bool homing = true;
        bool interpolation = true;
        if (native)
        {
            var options = JsonSerializer.Deserialize<NativeSettings>(
                File.ReadAllText(Path.Combine(directory, "MotionBench.Inovance.local.json")),
                new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
                }) ?? throw new InvalidDataException("汇川测试台配置为空。");
            if (!profile.Enabled || !profile.AllowNativeHardware || options.CardNumber < 0)
                throw new InvalidDataException("本地运动配置须显式允许开卡，并配置实际卡号。");

            var card = new INOVANCEControlCard();
            card.Options.CardNumber = options.CardNumber;
            card.Options.HomingAxisUnitsPerSecondConfirmed = homing = options.HomingAxisUnitsPerSecondConfirmed;
            card.Options.InterpolationProtocolConfirmed = interpolation = options.InterpolationProtocolConfirmed;
            controller = card;
        }
        else
        {
            profile.Enabled = true;
            profile.AllowNativeHardware = false;
            controller = new NoneControlCard();
        }

        var session = new MotionBenchSession(controller, profile, homing, interpolation);
        string deviceName = native ? "汇川实机" : "仿真";
        registry.RegisterInstance(session);
        registry.RegisterInstance(new MotionBenchAxisPage(session, deviceName));
    }

    protected override Window CreateShell() => Container.Resolve<MainWindow>();

    private sealed record NativeSettings(
        [property: JsonRequired] int CardNumber,
        bool HomingAxisUnitsPerSecondConfirmed,
        bool InterpolationProtocolConfirmed);
}
