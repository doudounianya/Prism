using Company.Hardware.ControlCard;
using Company.Hmi.Contracts;
using System.ComponentModel;
using System.Globalization;

namespace Company.FlyScan.Runtime;

public sealed class NativeIoMonitor : IIoMonitor
{
    private readonly NativeFlyScanWorkbench _workbench;
    private readonly Dictionary<(string Type, uint Bank, int Bit), DigitalPointState> _last = [];
    private string _type = "DI";
    private string? _group = "0";
    private bool _visible;

    public NativeIoMonitor(NativeFlyScanWorkbench workbench)
    {
        _workbench = workbench;
        Devices = [workbench.AxisDeviceName];
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public IReadOnlyList<string> Devices { get; }
    public IReadOnlyList<string> SignalTypes { get; } = ["DI", "DO"];
    public IReadOnlyList<string> Groups => Enumerable.Range(0, (int)(_type == "DI" ? _workbench.InputBankCount : _workbench.OutputBankCount))
        .Select(bank => bank.ToString(CultureInfo.InvariantCulture)).ToArray();
    public IReadOnlyList<IIoSignal> Items { get; private set; } = [];
    public string BindingLabel => "汇川 EtherCAT 绑定";
    public string ReadOnlyNotice => "只读监视。ON / OFF 表示汇川数字量位值。";
    public string Summary { get; private set; } = "";
    public string Message { get; private set; } = "";
    public string? SelectedDevice { get => Devices[0]; set { } }
    public string? SelectedSignalType
    {
        get => _type;
        set
        {
            if (value is null || value == _type || !SignalTypes.Contains(value)) return;
            _type = value;
            if (_group is null || !Groups.Contains(_group)) _group = Groups.FirstOrDefault();
            Notify(nameof(Groups), nameof(SelectedSignalType), nameof(SelectedGroup));
            Refresh();
        }
    }

    public string? SelectedGroup
    {
        get => _group;
        set
        {
            if (value is null || value == _group || !Groups.Contains(value)) return;
            _group = value;
            Notify(nameof(SelectedGroup));
            Refresh();
        }
    }

    public Task SetViewVisibleAsync(bool visible)
    {
        _visible = visible;
        Refresh();
        return Task.CompletedTask;
    }

    public void Refresh()
    {
        if (!_visible || !uint.TryParse(_group, CultureInfo.InvariantCulture, out uint bank)) return;
        var current = _workbench.GetIo(_type == "DI")?.Where(point => point.Bank == bank).ToDictionary(point => point.Bit);
        var signals = new List<IIoSignal>(16);
        for (int bit = 0; bit < 16; bit++)
        {
            bool? value = null;
            var key = (_type, bank, bit);
            if (current?.GetValueOrDefault(bit) is { Available: true, Valid: true } point)
            {
                value = point.Value;
                _last[key] = point;
            }
            _last.TryGetValue(key, out var last);
            string channel = bit.ToString("00", CultureInfo.InvariantCulture);
            string id = $"IO.{_type}[{bank}].{channel}";
            signals.Add(new Signal(channel, id, $"{_type} {bank}.{channel}", value, last,
                $"{Devices[0]} | EtherCAT | {id}"));
        }
        int online = signals.Count(item => item.Value.HasValue);
        int on = signals.Count(item => item.Value == true);
        Items = signals;
        Summary = $"ON {on}    OFF {online - on}    未知 {16 - online}";
        Message = current is null ? "等待汇川 EtherCAT 有效反馈。" : $"正在监控 {Devices[0]} / {_type}[{bank}]";
        Notify(nameof(Items), nameof(Summary), nameof(Message));
    }

    private void Notify(params string[] names)
    {
        foreach (var name in names) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private sealed record Signal(string Channel, string LogicalId, string DisplayName, bool? Value, DigitalPointState? Last,
        string BindingDetails) : IIoSignal
    {
        public string StateText => Value is true ? "ON" : Value is false ? "OFF" : "未知";
        public IoIndicator Indicator => Value is true ? IoIndicator.On : Value is false ? IoIndicator.Neutral : IoIndicator.ReadFailure;
        public string QualityText => Value.HasValue ? "Valid / Good" : "未知 · 等待当前连接读取";
        public string UpdatedText => Last?.UpdatedAt.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) ?? "—";
        public string LastValueText => Last?.Value.ToString() ?? "—";
        public string Error => Value.HasValue ? "" : "汇川反馈无效";
    }
}
