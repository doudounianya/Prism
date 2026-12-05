using Company.FlyScan.Runtime;
using Company.Hmi.Contracts;
using Company.Hmi.Presentation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

internal static partial class Program
{
    private static async Task VerifyStartupPreload(Window window, TabControl pages)
    {
        var log = (OperationLogView)window.FindName("LogPage");
        var trend = (ProductionTrendView)window.FindName("TrendPage");
        await Wait(() => log.IsLoaded && trend.IsLoaded &&
            ModelText(log, "Status")?.StartsWith("查到 ", StringComparison.Ordinal) == true &&
            Walk<DataGrid>(trend).Single().Items.Count > 0,
            "startup preloads history data and prepares hidden pages before first navigation");
        Check(pages.SelectedItem == window.FindName("DeviceTab") && !log.IsVisible && !trend.IsVisible &&
            Application.Current.Windows.OfType<Window>().Count(item => item.IsVisible) == 1,
            "startup keeps the device page active and displays no loading window");
    }

    private static async Task VerifyResidentPages(Window window, SimulatedIoMonitor io, AlarmHistoryView history,
        ProductionTrendView trend, OperationLogView operation)
    {
        var pages = (TabControl)window.FindName("Pages");
        var alarms = (TabControl)window.FindName("AlarmPages");
        var production = (TabControl)window.FindName("ProductionPages");
        T Named<T>(string name) where T : FrameworkElement => (T)window.FindName(name);

        pages.SelectedItem = Named<TabItem>("AlarmsTab");
        alarms.SelectedItem = Named<TabItem>("AlarmHistoryTab");
        await Idle();
        var grid = Walk<DataGrid>(history).First();
        var row = grid.Items[0];
        grid.SelectedItem = row;
        var filter = Bound<TextBox>(history, TextBox.TextProperty, "Filter.Keyword");
        filter.Text = "尚未提交的筛选";
        var pageState = ModelText(history, "Paging");

        pages.SelectedItem = Named<TabItem>("ProductionTab");
        production.SelectedItem = Named<TabItem>("TrendTab");
        await Idle();
        var trendGrid = Walk<DataGrid>(trend).Single();
        trendGrid.SelectedIndex = 0;
        var selectedTrend = trendGrid.SelectedItem;
        var trendDate = Bound<DatePicker>(trend, DatePicker.SelectedDateProperty, "Filter.FromDate");
        var draftDate = trendDate.SelectedDate!.Value.AddDays(-2);
        trendDate.SelectedDate = draftDate;

        pages.SelectedItem = Named<TabItem>("LogTab");
        await Idle();
        var logGrid = Walk<DataGrid>(operation).Single();
        logGrid.SelectedIndex = 0;
        var selectedLog = logGrid.SelectedItem;
        var keyword = Bound<TextBox>(operation, TextBox.TextProperty, "Keyword");
        keyword.Text = "保留操作日志筛选";

        pages.SelectedItem = Named<TabItem>("IoTab");
        await Idle();
        io.SelectedSignalType = "DO";
        io.SelectedGroup = "1";
        var ioView = Named<IoMonitorView>("IoPage");
        var signals = (DataGrid)ioView.FindName("Signals");
        signals.SelectedIndex = 5;
        string selectedSignal = ((IIoSignal)signals.SelectedItem).LogicalId;

        pages.SelectedItem = Named<TabItem>("AlarmsTab");
        await Idle();
        Check(history.IsLoaded && history.IsVisible && trend.IsLoaded && !trend.IsVisible &&
            ReferenceEquals(grid, Walk<DataGrid>(history).First()) && ReferenceEquals(row, grid.SelectedItem) &&
            filter.Text == "尚未提交的筛选" && ModelText(history, "Paging") == pageState,
            "page round-trip retains the alarm view, draft filter, paging and selected row");

        pages.SelectedItem = Named<TabItem>("ProductionTab");
        await Idle();
        Check(production.SelectedItem == Named<TabItem>("TrendTab") &&
            ReferenceEquals(selectedTrend, trendGrid.SelectedItem) && trendDate.SelectedDate == draftDate,
            "switching workspaces retains the production subtab, date filter and selected trend");

        pages.SelectedItem = Named<TabItem>("LogTab");
        await Idle();
        Check(ReferenceEquals(selectedLog, logGrid.SelectedItem) && keyword.Text == "保留操作日志筛选",
            "operation log keeps its filter and selected record across visits");

        pages.SelectedItem = Named<TabItem>("IoTab");
        await Idle();
        Check(io.SelectedSignalType == "DO" && io.SelectedGroup == "1" &&
            signals.SelectedItem is IIoSignal signal && signal.LogicalId == selectedSignal,
            "IO workspace refresh retains the bank, signal type and selected channel");
    }

    private static T Bound<T>(DependencyObject view, DependencyProperty property, string path) where T : FrameworkElement =>
        Walk<T>(view).Single(item => BindingOperations.GetBinding(item, property)?.Path.Path == path);

    private static string? ModelText(FrameworkElement view, string property) =>
        view.DataContext?.GetType().GetProperty(property)?.GetValue(view.DataContext)?.ToString();
}
