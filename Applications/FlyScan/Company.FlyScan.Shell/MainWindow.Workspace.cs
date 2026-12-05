using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Company.FlyScan.Shell;

public partial class MainWindow
{
    private HistoryPage[] _historyPreload = [];

    private async void PreloadWorkspace(object? sender, EventArgs e)
    {
        ContentRendered -= PreloadWorkspace;
        var cancellationToken = _preload.Token;
        try
        {
            await Task.WhenAll(PreloadHistoryAsync(cancellationToken), PreloadLayoutsAsync(cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private async Task PreloadHistoryAsync(CancellationToken cancellationToken)
    {
        await Dispatcher.Yield(DispatcherPriority.Background);
        foreach (var page in _historyPreload)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await page.PreloadAsync(cancellationToken);
        }
    }

    private async Task PreloadLayoutsAsync(CancellationToken cancellationToken)
    {
        foreach (TabItem tab in Pages.Items)
        {
            await Dispatcher.InvokeAsync(() => Pages.WarmPage(tab), DispatcherPriority.Background, cancellationToken);
            if (tab.Content is not ResidentTabControl inner) continue;
            foreach (TabItem child in inner.Items)
            {
                await Dispatcher.InvokeAsync(() => Pages.WarmPage(tab, () => inner.WarmPage(child)),
                    DispatcherPriority.Background, cancellationToken);
            }
        }
    }

    private static void RetainSelection<T>(FrameworkElement view, Func<T, string> key)
    {
        string? previous = null;
        view.IsVisibleChanged += (_, _) =>
        {
            if (view.FindName("Signals") is not DataGrid grid) return;
            if (view.IsVisible) RestoreSelection(grid, previous, key);
            else previous = grid.SelectedItem is T selected ? key(selected) : null;
        };
    }

    private static void RestoreSelection<T>(DataGrid grid, string? previous, Func<T, string> key)
    {
        if (previous is null) return;
        grid.SelectedItem = grid.Items.OfType<T>().FirstOrDefault(row => key(row) == previous);
    }
}
