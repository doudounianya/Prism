using Company.FlyScan.Device;
using Company.Hardware.ControlCard;
using System.ComponentModel;
using System.IO;
using System.Security.Principal;

namespace Company.FlyScan.Runtime;

/// <summary>在后台串行访问同一个汇川会话，为公共调试页面发布快照。</summary>
public sealed partial class NativeFlyScanWorkbench : ICylinderPageSource, IAxisPageSource
{
    private readonly object _gate = new();
    private readonly FlyScanCylinderSession _session;
    private readonly CylinderPermissionInput _permission;
    private readonly Func<bool> _authorized;
    private readonly Action<Action> _dispatch;
    private readonly string _settingsPath;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _polling;
    private volatile Snapshot _snapshot;
    private bool _closing;
    private bool _closed;

    public NativeFlyScanWorkbench(CylinderBackendConfiguration config, string configDirectory, string mappingPath,
        string settingsPath, Func<SecurityIdentifier, bool> authorized,
        Func<MotionConfiguration, string, Func<CylinderDefinition, CylinderSettings>,
            int, bool, FlyScanCylinderSession> open, Action<Action> dispatch)
    {
        var (motion, group, permission) = config.Resolve(configDirectory);
        _permission = permission;
        AxisAndIoEnabled = config.EnableAxisAndIo;
        SupportsHoming = AxisAndIoEnabled && config.HomingAxisUnitsPerSecondConfirmed;
        Axes = Array.AsReadOnly(motion.Axes);
        InputBankCount = motion.InputBankCount;
        OutputBankCount = motion.OutputBankCount;
        _authorized = () => authorized(group);
        _dispatch = dispatch;
        _settingsPath = settingsPath;
        var settings = new Dictionary<int, CylinderSettings>();
        _session = open(motion, mappingPath, cylinder =>
        {
            if (cylinder.Io.RetractInput == permission.Point || cylinder.Io.ExtendInput == permission.Point)
                throw new InvalidDataException("手动调试许可 DI 与气缸到位输入重复。");
            var value = CylinderSettingsFile.LoadHardware(SettingsPath(cylinder.Number));
            settings.Add(cylinder.Number, value);
            return value;
        }, config.CardNumber, SupportsHoming);
        _snapshot = new(false, 0, ReadFeedback(), settings);
        _polling = Task.Run(PollAsync);
    }

    public string DeviceName => "汇川 IMC30G-E · 气缸实机";
    public bool IsSimulation => false;
    public bool CanAdjust => _snapshot.Allowed;
    public long ContextVersion => _snapshot.Version;
    public IReadOnlyList<CylinderDefinition> Cylinders => _session.Cylinders;
    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? CylinderChanged;

    public CylinderFeedback ReadCylinder(int number) => _snapshot.Feedback[number];
    public CylinderSettings ReadCylinderSettings(int number) => _snapshot.Settings[number];
    public string? CylinderSettingsMessage(int number) => null;
    public bool CylinderSensorsEnabled(int number) => false;
    public void SetSimulatedCylinderSensors(int number, bool enabled) { }

    public Task<string> OperateCylinderAsync(int number, string action, long contextVersion) => Task.Run(() =>
    {
        lock (_gate)
        {
            if (!Refresh() || ContextVersion != contextVersion)
                return "需现场手动调试许可、有效反馈和 Windows 操作权限。";
            bool accepted = action switch
            {
                "Retract" => _session.TryStart(number, CylinderDirection.Retract, true),
                "Extend" => _session.TryStart(number, CylinderDirection.Extend, true),
                "Reset" => _session.TryReset(number, true),
                _ => false
            };
            Publish(_snapshot.Allowed);
            return accepted ? (action == "Reset" ? "气缸报警已复位。" : "气缸请求已接受，等待实际到位 DI。")
                : "气缸请求未执行，请检查动作状态、反馈及报警。";
        }
    });

    public Task<string> ConfigureCylinderAsync(int number, CylinderSettings settings, long contextVersion) => Task.Run(() =>
    {
        lock (_gate)
        {
            if (!Refresh() || ContextVersion != contextVersion || settings.VirtualSensor)
                return "操作条件已变化，请重新打开参数设置。";
            string? error = null;
            if (!_session.TryConfigure(number, settings, () =>
                CylinderSettingsFile.TrySave(SettingsPath(number), settings, out error), allowMotion: true))
                return error is null ? "当前气缸无法修改参数。" : "气缸参数保存失败，当前参数未更新。" + error;
            var next = new Dictionary<int, CylinderSettings>(_snapshot.Settings) { [number] = settings };
            Publish(_snapshot.Allowed, next);
            return "气缸实机参数已保存。";
        }
    });

    public async Task<bool> TryCloseAsync()
    {
        bool closed = await Task.Run(() =>
        {
            lock (_gate)
            {
                if (_closed) return true;
                _closing = true;
                Refresh();
                if (AxisAndIoEnabled && _axisActivity.Count != 0) Refresh();
                if (_axisActivity.Count != 0 || !_session.TryClose())
                {
                    Publish(false);
                    return false;
                }
                _closed = true;
                _shutdown.Cancel();
                return true;
            }
        }).ConfigureAwait(false);
        if (closed) await _polling.ConfigureAwait(false);
        return closed;
    }

    private async Task PollAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
        try
        {
            while (await timer.WaitForNextTickAsync(_shutdown.Token).ConfigureAwait(false))
                lock (_gate) Refresh();
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
    }

    private bool Refresh()
    {
        if (_closed) return false;
        var inputs = AxisAndIoEnabled ? _session.ReadIo(input: true) : null;
        bool? livePermission = AxisAndIoEnabled
            ? FindInput(inputs, _permission.Point) : _session.ReadInput(_permission.Point);
        bool allowed = !_closing && livePermission == _permission.ActiveLevel && _authorized();
        _session.Tick(allowed);
        if (AxisAndIoEnabled) RefreshAxisAndIo(inputs, allowed);
        Publish(allowed);
        return allowed;
    }

    private void Publish(bool allowed, Dictionary<int, CylinderSettings>? settings = null)
    {
        var current = _snapshot;
        var feedback = ReadFeedback();
        bool permissionChanged = current.Allowed != allowed;
        bool feedbackChanged = feedback.Any(item => current.Feedback[item.Key] != item.Value);
        if (!permissionChanged && !feedbackChanged && settings is null) return;
        _snapshot = new(allowed, current.Version + (permissionChanged ? 1 : 0), feedback, settings ?? current.Settings);
        _dispatch(() =>
        {
            if (permissionChanged) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
            if (feedbackChanged || settings is not null) CylinderChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    private Dictionary<int, CylinderFeedback> ReadFeedback() =>
        Cylinders.ToDictionary(cylinder => cylinder.Number, cylinder => _session.ReadFeedback(cylinder.Number));

    private string SettingsPath(int number) => CylinderSettingsFile.PathFor(_settingsPath, number)!;
    private sealed record Snapshot(bool Allowed, long Version, Dictionary<int, CylinderFeedback> Feedback,
        Dictionary<int, CylinderSettings> Settings);
}
