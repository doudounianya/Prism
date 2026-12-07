using Company.FlyScan.Device;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Company.FlyScan.Runtime;

internal static class CylinderSettingsFile
{
    internal static readonly CylinderSettings Defaults =
        new(new(50, 800, 200), new(50, 800, 200), VirtualSensor: false);

    internal static string? PathFor(string? firstPath, int cylinderNumber)
    {
        if (firstPath is null || cylinderNumber == 1) return firstPath;
        return Path.ChangeExtension(firstPath, $"{cylinderNumber:00}{Path.GetExtension(firstPath)}");
    }

    internal static CylinderSettings Load(string? path, out string? message)
    {
        message = null;
        if (path is null) return Defaults;

        try
        {
            return Read(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Defaults;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            message = "仿真气缸参数读取失败，已载入默认值。" + ex.Message;
            return Defaults;
        }
    }

    internal static CylinderSettings LoadHardware(string path)
    {
        try
        {
            var settings = Read(path);
            if (settings.VirtualSensor) throw new InvalidDataException("汇川气缸必须使用实际到位 DI。");
            return settings;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Defaults;
        }
    }

    private static CylinderSettings Read(string path)
    {
        var stored = SimulationJson.Read<StoredSettings>(path);
        var settings = new CylinderSettings(
            stored.Retract?.ToTiming() ?? throw new InvalidDataException("缺少缩回延时。"),
            stored.Extend?.ToTiming() ?? throw new InvalidDataException("缺少伸出延时。"),
            stored.VirtualSensor);
        if (!settings.IsValid()) throw new InvalidDataException("气缸延时配置无效。");
        return settings;
    }

    internal static bool TrySave(string path, CylinderSettings settings, out string? error)
    {
        try
        {
            SimulationJson.Write(path, settings);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }

    private sealed record StoredSettings(
        [property: JsonRequired] StoredTiming? Retract, [property: JsonRequired] StoredTiming? Extend,
        [property: JsonRequired] bool VirtualSensor);

    private sealed record StoredTiming([property: JsonRequired] int ArrivalDelay, [property: JsonRequired] int Timeout,
        [property: JsonRequired] int SimulationTime)
    {
        public CylinderTiming ToTiming() => new(ArrivalDelay, Timeout, SimulationTime);
    }
}
