using System.Windows;
using System.Windows.Controls;

namespace Company.FlyScan.Shell;

/// <summary>飞拍工作台的页签只切换可见性，保留已经挂接的页面树。</summary>
[TemplatePart(Name = "PART_ResidentPages", Type = typeof(Grid))]
public sealed class ResidentTabControl : TabControl
{
    private readonly Dictionary<TabItem, ContentPresenter> _pages = [];
    private Grid? _host;

    public override void OnApplyTemplate()
    {
        _host?.Children.Clear();
        base.OnApplyTemplate();
        _host = GetTemplateChild("PART_ResidentPages") as Grid;
        if (_host is null) return;
        foreach (var page in _pages.Values) _host.Children.Add(page);
        ShowSelected();
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        base.OnSelectionChanged(e);
        ShowSelected();
    }

    private void ShowSelected()
    {
        if (_host is null) return;
        var next = SelectedItem is TabItem { Content: not null } selected ? Retain(selected) : null;
        foreach (var presenter in _pages.Values)
            presenter.Visibility = ReferenceEquals(presenter, next) ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void WarmPage(TabItem tab, Action? warmChildren = null)
    {
        ApplyTemplate();
        if (_host is null || tab.Content is null) return;
        var presenter = Retain(tab);
        if (!ReferenceEquals(tab, SelectedItem)) presenter.Visibility = Visibility.Hidden;
        try
        {
            // Hidden participates in layout, but the page's monitoring and command scopes stay inactive.
            UpdateLayout();
            warmChildren?.Invoke();
        }
        finally
        {
            presenter.Visibility = ReferenceEquals(tab, SelectedItem) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private ContentPresenter Retain(TabItem tab)
    {
        if (_pages.TryGetValue(tab, out var presenter)) return presenter;
        presenter = new ContentPresenter { Content = tab.Content, Visibility = Visibility.Collapsed };
        _pages.Add(tab, presenter);
        _host!.Children.Add(presenter);
        return presenter;
    }
}
