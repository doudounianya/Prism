using Company.FlyScan.Device;
using Company.Hardware.ControlCard;
using Company.Hardware.ControlCard.None;

namespace Company.FlyScan.Runtime;

/// <summary>仿真装配与测试输入。真实设备服务通过 IMotionController 使用驱动。</summary>
internal sealed class SimulatedMotionCard
{
    private readonly NoneControlCard _driver;

    public SimulatedMotionCard(MotionConfiguration profile, TimeProvider clock)
    {
        _driver = NoneControlCard.CreateForSimulation(clock);
        Device = new FlyScanDeviceService(_driver, profile);
    }

    public FlyScanDeviceService Device { get; }

    public bool SetInput(uint bank, int bit, bool value) => _driver.SetSimulatedInput(bank, bit, value);

    public bool ReadPath(CoordinateId coordinate, out IReadOnlyList<SimulationPathSlice> trace) =>
        _driver.ReadSimulatedPath(coordinate, out trace);
}
