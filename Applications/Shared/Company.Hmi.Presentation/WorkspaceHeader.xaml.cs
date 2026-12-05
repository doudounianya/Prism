using System.Windows;
using System.Windows.Controls;

namespace Company.Hmi.Presentation;

/// <summary>工作台顶部布局。菜单、账号操作和状态反馈由产品提供。</summary>
public partial class WorkspaceHeader : UserControl
{
    public static readonly DependencyProperty ProductTitleProperty =
        DependencyProperty.Register(nameof(ProductTitle), typeof(string), typeof(WorkspaceHeader));
    public static readonly DependencyProperty ProductDetailProperty =
        DependencyProperty.Register(nameof(ProductDetail), typeof(string), typeof(WorkspaceHeader));
    public static readonly DependencyProperty NavigationContentProperty =
        DependencyProperty.Register(nameof(NavigationContent), typeof(object), typeof(WorkspaceHeader));
    public static readonly DependencyProperty AccountContentProperty =
        DependencyProperty.Register(nameof(AccountContent), typeof(object), typeof(WorkspaceHeader));
    public static readonly DependencyProperty ModeTextProperty =
        DependencyProperty.Register(nameof(ModeText), typeof(string), typeof(WorkspaceHeader));
    public static readonly DependencyProperty StateTextProperty =
        DependencyProperty.Register(nameof(StateText), typeof(string), typeof(WorkspaceHeader));
    public static readonly DependencyProperty ConnectionTextProperty =
        DependencyProperty.Register(nameof(ConnectionText), typeof(string), typeof(WorkspaceHeader));
    public static readonly DependencyProperty PermissionTextProperty =
        DependencyProperty.Register(nameof(PermissionText), typeof(string), typeof(WorkspaceHeader));
    public static readonly DependencyProperty ModeHintProperty =
        DependencyProperty.Register(nameof(ModeHint), typeof(string), typeof(WorkspaceHeader));
    public static readonly DependencyProperty ConnectionHintProperty =
        DependencyProperty.Register(nameof(ConnectionHint), typeof(string), typeof(WorkspaceHeader));

    public string? ProductTitle { get => (string?)GetValue(ProductTitleProperty); set => SetValue(ProductTitleProperty, value); }
    public string? ProductDetail { get => (string?)GetValue(ProductDetailProperty); set => SetValue(ProductDetailProperty, value); }
    public object? NavigationContent { get => GetValue(NavigationContentProperty); set => SetValue(NavigationContentProperty, value); }
    public object? AccountContent { get => GetValue(AccountContentProperty); set => SetValue(AccountContentProperty, value); }
    public string? ModeText { get => (string?)GetValue(ModeTextProperty); set => SetValue(ModeTextProperty, value); }
    public string? StateText { get => (string?)GetValue(StateTextProperty); set => SetValue(StateTextProperty, value); }
    public string? ConnectionText { get => (string?)GetValue(ConnectionTextProperty); set => SetValue(ConnectionTextProperty, value); }
    public string? PermissionText { get => (string?)GetValue(PermissionTextProperty); set => SetValue(PermissionTextProperty, value); }
    public string? ModeHint { get => (string?)GetValue(ModeHintProperty); set => SetValue(ModeHintProperty, value); }
    public string? ConnectionHint { get => (string?)GetValue(ConnectionHintProperty); set => SetValue(ConnectionHintProperty, value); }

    public WorkspaceHeader() => InitializeComponent();
}
