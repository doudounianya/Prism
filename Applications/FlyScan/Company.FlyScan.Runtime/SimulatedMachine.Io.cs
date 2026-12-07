using Company.FlyScan.Device;
using Company.Hardware.ControlCard;

namespace Company.FlyScan.Runtime;

public sealed partial class SimulatedMachine
{
    internal const uint GeneralIoBank = CylinderIoConfiguration.ReservedBankCount - 1;
    private SimulatedMotionCard? _sampleIo;
    internal event EventHandler? GeneralIoChanged;

    internal IReadOnlyDictionary<int, DigitalPointState>? ReadGeneralIo(bool input) =>
        CardConnected ? _device.ReadDigitalBank(GeneralIoBank, input) : null;

    /// <summary>在飞拍仿真的通用 DI 组注入测试信号。</summary>
    public bool SetSimulatedInput(int bit, bool value)
    {
        if (!CardConnected || !_simulation.SetInput(GeneralIoBank, bit, value)) return false;
        GeneralIoChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>通过设备服务写入仿真通用 DO 组，供离线调试验证。</summary>
    public bool TryWriteSimulatedOutput(int bit, bool value, out string message)
    {
        if (!CanAdjust)
        {
            message = "需手动调试、有效反馈和对应角色。";
            return false;
        }

        if (!_device.WriteOutput(GeneralIoBank, bit, value, out message)) return false;
        GeneralIoChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    internal bool SampleIoConnected => _sampleIo is not null;

    internal void SetSampleIoConnection(bool connected)
    {
        if (connected && _sampleIo is null)
        {
            _sampleIo = new SimulatedMotionCard(new MotionConfiguration
            {
                Enabled = true,
                AllowNativeHardware = false,
                InputBankCount = 2,
                OutputBankCount = 2
            }, TimeProvider.System);
            _sampleIo.SetInput(0, 1, true);
            _sampleIo.SetInput(1, 5, true);
        }
        else if (!connected)
        {
            _sampleIo?.Device.Dispose();
            _sampleIo = null;
        }
    }

    internal IReadOnlyDictionary<int, DigitalPointState>? ReadSampleIo(uint bank, bool input) =>
        _sampleIo?.Device.ReadDigitalBank(bank, input);
}
