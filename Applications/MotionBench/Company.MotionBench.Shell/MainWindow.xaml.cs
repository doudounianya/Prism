using Company.MotionBench.Runtime;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;

namespace Company.MotionBench.Shell;

public partial class MainWindow : Window
{
    private readonly MotionBenchSession _session;
    private readonly MotionBenchAxisPage _axisPage;
    private readonly DispatcherTimer _refresh;
    private bool _refreshing;
    private bool _closing;
    private bool _allowClose;
    private BenchFeedback _feedback = new(false, [], null);

    public MainWindow(MotionBenchSession session, MotionBenchAxisPage axisPage)
    {
        _session = session;
        _axisPage = axisPage;
        InitializeComponent();
        AxisParameters.DataContext = axisPage;
        UpdateFeedback(_feedback);
        _refresh = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Background,
            (_, _) => Refresh(), Dispatcher);
        Closed += (_, _) => _refresh.Stop();
    }

    private async void Refresh()
    {
        if (_refreshing || _closing) return;
        _refreshing = true;
        try { await ExecuteAsync(async () => UpdateFeedback(await _session.ReadAsync())); }
        finally { _refreshing = false; }
    }

    private async void ChangeConnection(object sender, RoutedEventArgs e) => await ExecuteCommandAsync(
        _feedback.Connected ? _session.DisconnectAsync : _session.ConnectAsync);

    private async void StopAll(object sender, RoutedEventArgs e) => await ExecuteCommandAsync(_session.StopAllAsync);
    private async void CancelLine(object sender, RoutedEventArgs e) => await ExecuteCommandAsync(_session.CancelAsync);

    private async void RunLine(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(TargetX.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var x) ||
            !double.TryParse(TargetY.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var y))
        {
            Message.Text = "请输入有效的 X 和 Y 终点。";
            return;
        }
        await ExecuteCommandAsync(() => _session.StartLineAsync(x, y));
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_allowClose) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        IsEnabled = false;
        try
        {
            await ExecuteAsync(async () =>
            {
                await _axisPage.SetViewVisibleAsync(false);
                var result = await _session.DisconnectAsync();
                Message.Text = result.Message;
                if (!result.Accepted)
                {
                    await _axisPage.SetViewVisibleAsync(AxisParameters.IsVisible);
                    return;
                }
                _allowClose = true;
                _ = Dispatcher.BeginInvoke(Close);
            });
        }
        finally
        {
            _closing = false;
            IsEnabled = !_allowClose;
        }
    }

    private Task ExecuteCommandAsync(Func<Task<BenchResult>> command) => ExecuteAsync(async () =>
    {
        var result = await command();
        Message.Text = string.IsNullOrWhiteSpace(result.Message)
            ? (result.Accepted ? "请求已接受。" : "请求未执行。") : result.Message;
        UpdateFeedback(await _session.ReadAsync());
    });

    private async Task ExecuteAsync(Func<Task> operation)
    {
        try { await operation(); }
        catch (Exception error) { Message.Text = error.Message; }
    }

    private void UpdateFeedback(BenchFeedback feedback)
    {
        _feedback = feedback;
        _axisPage.Update(feedback);
        ConnectionStatus.Text = $"{_axisPage.SelectedDevice.Name} · {(feedback.Connected ? "已连接" : "未连接")}";
        ConnectButton.Content = feedback.Connected ? "断开" : "连接";
        var group = feedback.Coordinate;
        bool occupied = group is { Busy: true } or { Queued: true } or { Paused: true } or { Enabled: true };
        RunLineButton.IsEnabled = _session.SupportsInterpolation && group is { Valid: true } &&
            !occupied && feedback.Axes.Count == 2 && feedback.Axes.All(axis =>
                axis is { Valid: true, Enable: true, Homed: true, Busy: false, Paused: false, Alarm: false, EmergencyStop: false });
        string state = !_session.SupportsInterpolation ? "插补协议待确认" : group switch
        {
            { Valid: false } => "反馈无效",
            { Alarm: true } => "插补故障 · " + group.ErrorMessage,
            { Paused: true } => "已暂停",
            { Busy: true } or { Enabled: true } => "运动中",
            { Queued: true } => "等待运行",
            { Cleared: true } => "已清除",
            { Arrived: true } => "已到位",
            null => "未连接",
            _ => "等待任务"
        };
        var positions = _session.Group.Axes.Select(axis =>
        {
            var item = feedback.Axes.FirstOrDefault(item => item.Axis == axis && item.Valid);
            return item is null ? $"{axis} —" : $"{axis} {item.ActualPosition:0.###} mm";
        });
        GroupStatus.Text = $"{state}    {string.Join("    ", positions)}";
    }
}
