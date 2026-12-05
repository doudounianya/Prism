using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Company.Hmi.Presentation.Accounts
{
    /// <summary>
    /// 启动登录页的视图交互。产品通过绑定提供登录及语言切换命令。
    /// 账号认证及会话切换由绑定的登录视图模型负责。
    /// </summary>
    public partial class LoginView : UserControl
    {
        public LoginView() => InitializeComponent();

        /// <summary>无标题栏时保留关闭入口，不绕过宿主已有的托盘/取消/关闭确认流程。</summary>
        private void CloseLoginClicked(object sender, RoutedEventArgs e) => Window.GetWindow(this)?.Close();

        /// <summary>标题及空白处可拖动窗口；输入框、按钮和滚动部件的交互不触发拖动。</summary>
        private void DragBlankArea(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed) return;
            for (var source = e.OriginalSource as DependencyObject; source is not null && !ReferenceEquals(source, this);)
            {
                if (source is System.Windows.Controls.Primitives.ButtonBase or
                    System.Windows.Controls.Primitives.TextBoxBase or PasswordBox or
                    System.Windows.Controls.Primitives.ScrollBar or System.Windows.Controls.Primitives.Thumb) return;
                source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
            }
            if (Window.GetWindow(this) is not { } window) return;
            try { window.DragMove(); e.Handled = true; }
            catch (InvalidOperationException) { /* 鼠标已松开时不再启动系统拖动。 */ }
        }
    }
}
