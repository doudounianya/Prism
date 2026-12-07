using System.Text.Json;
using System.Text.Json.Serialization;

namespace Company.FlyScan.Device;

public sealed record CylinderDefinition(int Number, string Name, CylinderIo Io)
{
    public override string ToString() => Name;
}

public static class CylinderIoConfiguration
{
    public const int MaxNumber = 16;
    private const uint MaxBank = 4095;
    public const uint ReservedBankCount = 2;
    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static IReadOnlyList<CylinderDefinition> Load(string path)
    {
        var document = JsonSerializer.Deserialize<Profile>(File.ReadAllText(path), Format)
            ?? throw new InvalidDataException("气缸配置为空。");
        var entries = document.Cylinders ?? throw new InvalidDataException("气缸配置缺少气缸清单。");
        var numbers = new HashSet<int>();
        var inputs = new HashSet<CylinderIoPoint>();
        var outputs = new HashSet<CylinderIoPoint>();
        var cylinders = new List<CylinderDefinition>();
        foreach (var entry in entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Name) ||
                entry.Number is < 1 or > MaxNumber || !numbers.Add(entry.Number))
                throw new InvalidDataException($"气缸编号须在 1～{MaxNumber} 内且唯一，名称不能为空。");
            var io = new CylinderIo(
                AddPoint(entry.RetractInput, inputs, "DI", entry.Number),
                AddPoint(entry.ExtendInput, inputs, "DI", entry.Number),
                AddPoint(entry.RetractOutput, outputs, "DO", entry.Number),
                AddPoint(entry.ExtendOutput, outputs, "DO", entry.Number));
            cylinders.Add(new(entry.Number, entry.Name.Trim(), io));
        }
        return cylinders.AsReadOnly();
    }

    private static CylinderIoPoint AddPoint(Point? definition, HashSet<CylinderIoPoint> points, string type, int number)
    {
        if (definition is null || definition.Bank is < ReservedBankCount or > MaxBank ||
            definition.Bit is < 0 or > 15)
            throw new InvalidDataException($"气缸 {number} 的 {type} 点位无效。FlyScan IO 组 0、1 已保留给扫描握手和通用 IO。");
        var point = new CylinderIoPoint(definition.Bank, definition.Bit);
        if (!points.Add(point))
            throw new InvalidDataException($"气缸 {number} 的 {type}[{point.Bank}].{point.Bit:00} 点位重复。");
        return point;
    }

    private sealed record Profile([property: JsonRequired] Entry?[]? Cylinders);
    private sealed record Entry([property: JsonRequired] int Number, [property: JsonRequired] string? Name,
        [property: JsonRequired] Point? RetractInput, [property: JsonRequired] Point? ExtendInput,
        [property: JsonRequired] Point? RetractOutput, [property: JsonRequired] Point? ExtendOutput);
    private sealed record Point([property: JsonRequired] uint Bank, [property: JsonRequired] int Bit);
}
