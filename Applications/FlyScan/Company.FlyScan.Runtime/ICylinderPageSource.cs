using Company.FlyScan.Device;
using System.ComponentModel;

namespace Company.FlyScan.Runtime;

public interface ICylinderPageSource : INotifyPropertyChanged
{
    string DeviceName { get; }
    bool IsSimulation { get; }
    bool CanAdjust { get; }
    long ContextVersion { get; }
    IReadOnlyList<CylinderDefinition> Cylinders { get; }
    event EventHandler? CylinderChanged;
    CylinderFeedback ReadCylinder(int number);
    CylinderSettings ReadCylinderSettings(int number);
    string? CylinderSettingsMessage(int number);
    bool CylinderSensorsEnabled(int number);
    void SetSimulatedCylinderSensors(int number, bool enabled);
    Task<string> OperateCylinderAsync(int number, string action, long contextVersion);
    Task<string> ConfigureCylinderAsync(int number, CylinderSettings settings, long contextVersion);
}
