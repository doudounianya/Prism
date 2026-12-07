using Company.FlyScan.Device;
using Company.Hardware.ControlCard;
using Company.Hardware.ControlCard.INOVANCE;

namespace Company.FlyScan.Inovance;

/// <summary>FlyScan 的汇川气缸装配入口。由实机宿主显式调用，并独占指定控制卡会话。</summary>
public static class InovanceCylinders
{
    public static FlyScanCylinderSession Open(MotionConfiguration profile, string mappingPath,
        Func<CylinderDefinition, CylinderSettings> settingsFor, int cardNumber = 0,
        bool homingAxisUnitsPerSecondConfirmed = false)
    {
        var controller = new INOVANCEControlCard();
        controller.Options.CardNumber = cardNumber;
        controller.Options.HomingAxisUnitsPerSecondConfirmed = homingAxisUnitsPerSecondConfirmed;
        return Open(controller, profile, mappingPath, settingsFor, TimeProvider.System);
    }

    internal static FlyScanCylinderSession Open(INOVANCEControlCard controller, MotionConfiguration profile,
        string mappingPath, Func<CylinderDefinition, CylinderSettings> settingsFor, TimeProvider clock) =>
        new(controller, profile, mappingPath, settingsFor, clock);
}
