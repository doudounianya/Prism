using Company.FlyScan.Device;
using System.IO;
using System.Text.Json.Serialization;

namespace Company.FlyScan.Runtime;

public sealed record SimulatedCylinderDefinition(int Number, string Name, CylinderIo Io)
{
    public override string ToString() => Name;
}

internal static class SimulatedCylinderConfiguration
{
    internal const int MaxNumber = 16;
    internal const uint MaxBank = 4095;

    internal static IReadOnlyList<SimulatedCylinderDefinition> Load(string? path)
    {
        // 保留未提供气缸配置的既有仿真调用。
        if (path is null) return [new(1, "仿真双作用气缸", new(2, 0, 1, 0, 1))];

        var document = SimulationJson.Read<Profile>(path);
        var entries = document.Cylinders ?? throw new InvalidDataException("气缸配置缺少气缸清单。");
        var numbers = new HashSet<int>();
        var inputs = new HashSet<CylinderIoPoint>();
        var outputs = new HashSet<CylinderIoPoint>();
        var cylinders = new List<SimulatedCylinderDefinition>();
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
        if (definition is null || definition.Bank is <= SimulatedMachine.GeneralIoBank or > MaxBank ||
            definition.Bit is < 0 or > 15)
            throw new InvalidDataException($"气缸 {number} 的 {type} 点位无效。仿真组 0、1 已保留给扫描握手和通用 IO。");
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
