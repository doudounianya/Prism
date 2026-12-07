using Company.FlyScan.Device;
using Company.Hardware.ControlCard;
using System.IO;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Company.FlyScan.Runtime;

public sealed record CylinderBackendConfiguration([property: JsonRequired] string Backend, int CardNumber,
    string? MotionProfile, string? OperatorGroupSid, CylinderPermissionInput? ManualDebugInput,
    bool EnableAxisAndIo = false, bool HomingAxisUnitsPerSecondConfirmed = false)
{
    public const string FileName = "FlyScan.CylinderBackend.local.json";
    public bool IsNative => Backend == "inovance";

    public static CylinderBackendConfiguration Load(string configDirectory)
    {
        try
        {
            var json = File.ReadAllText(Path.Combine(configDirectory, FileName));
            var format = new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
            };
            var config = JsonSerializer.Deserialize<CylinderBackendConfiguration>(json, format);
            if (config?.Backend is not ("simulation" or "inovance"))
                throw new InvalidDataException("气缸后端须为 simulation 或 inovance。");
            return config;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new("simulation", 0, null, null, null);
        }
    }

    public (MotionConfiguration Motion, SecurityIdentifier Group, CylinderPermissionInput Permission) Resolve(string configDirectory)
    {
        if (!IsNative || CardNumber < 0 || string.IsNullOrWhiteSpace(MotionProfile) ||
            MotionProfile.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            !MotionProfile.EndsWith(".local.json", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(OperatorGroupSid) || ManualDebugInput is not { Bit: >= 0 and < 16 } permission)
            throw new InvalidDataException("汇川会话需要配置卡号、本机运动配置、Windows 授权组 SID 和手动调试许可 DI。");
        var securityGroup = new SecurityIdentifier(OperatorGroupSid);
        if (!securityGroup.IsAccountSid() || securityGroup.IsWellKnown(WellKnownSidType.AccountAdministratorSid) ||
            securityGroup.IsWellKnown(WellKnownSidType.AccountGuestSid))
            throw new InvalidDataException("请配置专用于设备调试的 Windows 安全组 SID。");

        var motion = MotionConfigurationFile.Load(Path.Combine(configDirectory, MotionProfile));
        if (!motion.Enabled || !motion.AllowNativeHardware)
            throw new InvalidDataException("现场运动配置需要显式启用控制卡及原生硬件访问。");
        if (permission.Bank >= motion.InputBankCount)
            throw new InvalidDataException("手动调试许可 DI 超出控制卡配置的输入组范围。");
        return (motion, securityGroup, permission);
    }
}

public sealed record CylinderPermissionInput([property: JsonRequired] uint Bank, [property: JsonRequired] int Bit,
    [property: JsonRequired] bool ActiveLevel)
{
    public CylinderIoPoint Point => new(Bank, Bit);
}
