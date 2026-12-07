using Company.Hardware.ControlCard;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Company.FlyScan.Runtime;

public sealed record FlyScanStationConfiguration(
    [property: JsonRequired] string MotionProfile,
    [property: JsonRequired] string ScanCoordinate,
    [property: JsonRequired] string RotationSynchronization)
{
    public const string FileName = "FlyScan.Station.json";
    public const string LocalFileName = "FlyScan.Station.local.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static FlyScanStationConfiguration Load(string configurationDirectory)
    {
        var local = Path.Combine(configurationDirectory, LocalFileName);
        var packaged = Path.Combine(configurationDirectory, FileName);
        return File.Exists(local) ? Read(File.OpenRead(local)) :
            File.Exists(packaged) ? Read(File.OpenRead(packaged)) : LoadDefault();
    }

    internal static FlyScanStationConfiguration LoadDefault() =>
        Read(typeof(FlyScanStationConfiguration).Assembly.GetManifestResourceStream(FileName)
            ?? throw new InvalidOperationException("FlyScan 默认工位配置缺失。"));

    private static FlyScanStationConfiguration Read(Stream stream)
    {
        using (stream)
        {
            if (stream.Length > 16 * 1024) throw new InvalidDataException("FlyScan 工位配置过大。");
            return JsonSerializer.Deserialize<FlyScanStationConfiguration>(stream, JsonOptions)
                ?? throw new InvalidDataException("FlyScan 工位配置为空。");
        }
    }

    public string ResolveMotionProfile(string configurationDirectory)
    {
        if (string.IsNullOrWhiteSpace(MotionProfile) ||
            MotionProfile.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            !MotionProfile.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("工位的运动配置须为 Config 目录下的 JSON 文件名。");
        return Path.Combine(configurationDirectory, MotionProfile);
    }

    internal (CoordinateId Coordinate, AxisId[] Axes) Bind(MotionConfiguration profile)
    {
        var coordinate = new CoordinateId(ScanCoordinate);
        var group = profile.Coordinates.SingleOrDefault(item => item.CoordinateId == coordinate);
        var synchronization = profile.Synchronizations.SingleOrDefault(item => item.Id == RotationSynchronization);
        if (group is not { CoordinateEnabled: true, Axes.Length: 3 } ||
            synchronization is not { Enabled: true, Ratio: 1 } ||
            synchronization.MasterAxis != group.Axes[2])
            throw new InvalidDataException("飞拍工位需要已启用的三轴插补组及其第三轴的 1:1 旋转跟随。");
        var axes = group.Axes.Append(synchronization.SlaveAxis).ToArray();
        var units = axes.Select(id => profile.Axes.Single(axis => axis.Axis == id).Unit);
        if (!units.SequenceEqual([MotionAxisUnit.Millimetre, MotionAxisUnit.Millimetre, MotionAxisUnit.Degree, MotionAxisUnit.Degree]))
            throw new InvalidDataException("飞拍工位的 X、Y 轴须用毫米，旋转主从轴须用角度。");
        return (coordinate, axes);
    }
}
