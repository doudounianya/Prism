using Company.Hardware.ControlCard;
using System.ComponentModel;

namespace Company.FlyScan.Runtime;

public interface IAxisPageSource : INotifyPropertyChanged
{
    string AxisDeviceName { get; }
    bool IsAxisSimulation { get; }
    bool SupportsHoming { get; }
    bool CanAdjust { get; }
    long ContextVersion { get; }
    IReadOnlyList<AxisConfiguration> Axes { get; }
    bool IsFollower(AxisId axis);
    AxisState? ReadAxis(AxisId axis);
    Task<(bool Accepted, string Message)> OperateAxisAsync(AxisId axis, string action, double position,
        long contextVersion, CancellationToken hold = default);
    Task ReleaseAxisJogAsync();
}
