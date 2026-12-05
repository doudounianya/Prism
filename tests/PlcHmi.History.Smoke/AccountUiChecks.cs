using System.Diagnostics;
using System.Windows;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Controls;
using Company.Platform.Shared.Login;

internal static partial class Program
{
    private static async Task VerifyAccountViews(Window main, ISession session, IUserAccountService accounts, string secret)
    {
        const string operatorName = "prism-account-ui-operator";
        string newSecret = secret + "-changed";
        string operatorPassword = secret + "-operator";
        string resetPassword = secret + "-reset";

        Button AccountButton() => Walk<Button>(main).Single(button => button.IsVisible &&
            button.GetBindingExpression(Button.CommandProperty)?.ParentBinding.Path.Path == "AccountCommand");

        var (passwordWindow, passwordForm) = await OpenAccountView(AccountButton(), "修改本人密码", "ChangePasswordView");
        var userName = (TextBox)passwordForm.FindName("UserNameInput");
        Check(userName.Text == UserName && !userName.IsEnabled, "shared password dialog targets the signed-in account");
        SetAccountPassword(passwordForm, "OldPasswordInput", secret + "-wrong");
        SetAccountPassword(passwordForm, "NewPasswordInput", newSecret);
        SetAccountPassword(passwordForm, "ConfirmationInput", newSecret);
        Click(FindButton(passwordForm, "确认修改"));
        await Wait(() => ShowsAccountStatus(passwordForm, "原密码错误"), "the password dialog rejects an incorrect old password");
        SetAccountPassword(passwordForm, "OldPasswordInput", secret);
        Click(FindButton(passwordForm, "确认修改"));
        await Wait(() => ShowsAccountStatus(passwordForm, "密码已修改"), "the password dialog confirms the password change");
        Check(await accounts.AuthenticateAsync(UserName, secret) is null &&
            await accounts.AuthenticateAsync(UserName, newSecret) is not null, "only the new password authenticates");
        await CloseAccountWindow(passwordWindow, "关闭");

        Click(FindButton(main, "系统设置"));
        Window? settings = null;
        await Wait(() => (settings = Application.Current.Windows.OfType<Window>()
            .SingleOrDefault(window => window.IsVisible && window.Title == "系统设置")) is not null,
            "system settings open for the administrator");
        Walk<TabControl>(settings!).Single(tab => tab.Items.Count == 2).SelectedIndex = 1;
        await Wait(() => Walk<Button>(settings!).Any(button => button.IsVisible && Equals(button.Content, "管理用户")),
            "settings expose user management");
        var (usersWindow, usersForm) = await OpenAccountView(FindButton(settings!, "管理用户"), "用户管理", "UserManagementView");
        var users = (DataGrid)usersForm.FindName("UsersGrid");
        await Wait(() => users.Items.OfType<UserAccountInfo>().Any(user => user.UserName == UserName),
            "the shared user grid loads the administrator");
        SetAccountText(usersForm, "NewUserNameInput", operatorName);
        SetAccountPassword(usersForm, "NewUserPasswordInput", operatorPassword);
        SetAccountPassword(usersForm, "NewUserConfirmationInput", operatorPassword);
        Click(FindButton(usersForm, "创建用户"));
        await Wait(() => users.Items.OfType<UserAccountInfo>().Any(user => user.UserName == operatorName) &&
            ShowsAccountStatus(usersForm, "用户已创建"), "the shared user form creates an operator");
        users.SelectedItem = users.Items.OfType<UserAccountInfo>().Single(user => user.UserName == operatorName);
        Walk<TabControl>(usersForm).Single().SelectedIndex = 1;
        await Wait(() => ((PasswordBox)usersForm.FindName("ResetPasswordInput")).IsVisible &&
            FindButton(usersForm, "重置密码").IsEnabled, "the shared reset form follows the selected user");
        SetAccountPassword(usersForm, "ResetPasswordInput", resetPassword);
        SetAccountPassword(usersForm, "ResetConfirmationInput", resetPassword);
        Click(FindButton(usersForm, "重置密码"));
        await Wait(() => ShowsAccountStatus(usersForm, "密码已重置"), "the administrator resets the selected password");
        Check(await accounts.AuthenticateAsync(operatorName, operatorPassword) is null &&
            await accounts.AuthenticateAsync(operatorName, resetPassword) is not null, "only the reset password authenticates");
        uint uiThread = GetCurrentThreadId();
        var confirmed = Task.Run(() => ConfirmTestAccountDeletion(uiThread));
        Click(FindButton(usersForm, "删除选中用户"));
        await confirmed;
        await Wait(() => users.Items.OfType<UserAccountInfo>().All(user => user.UserName != operatorName) &&
            ShowsAccountStatus(usersForm, "用户已删除"), "confirmed deletion removes the synthetic account");
        Check(await accounts.AuthenticateAsync(operatorName, resetPassword) is null, "the deleted account can no longer authenticate");
        await CloseAccountWindow(usersWindow, "关闭");
        await CloseAccountWindow(settings!, "取消");

        await Logout(main, session);
        var (signInWindow, signInForm) = await OpenAccountView(AccountButton(), "登录账号", "SignInView");
        SetAccountText(signInForm, "UserNameInput", UserName);
        SetAccountPassword(signInForm, "PasswordInput", secret);
        Click(FindButton(signInForm, "登录"));
        await Wait(() => ShowsAccountStatus(signInForm, "用户名或密码错误") && session.CurrentUser.Id == 0,
            "the common sign-in prompt rejects the old password");
        SetAccountPassword(signInForm, "PasswordInput", newSecret);
        Click(FindButton(signInForm, "登录"));
        await Wait(() => !signInWindow.IsVisible && session.CurrentUser is { Id: > 0, UserName: UserName },
            "the common sign-in prompt restores the session with the new password");
    }

    private static async Task<(Window Window, UserControl Form)> OpenAccountView(Button action, string title, string view)
    {
        Click(action);
        Window? window = null;
        await Wait(() => (window = Application.Current.Windows.OfType<Window>()
            .SingleOrDefault(item => item.IsVisible && item.Title == title)) is not null, "opens account dialog " + title);
        return (window!, Walk<UserControl>(window!).Single(item =>
            item.GetType().FullName == "Company.Hmi.Presentation.Accounts." + view));
    }

    private static async Task CloseAccountWindow(Window window, string action)
    {
        Click(FindButton(window, action));
        await Wait(() => !window.IsVisible, "closes account dialog using " + action);
    }

    private static bool ShowsAccountStatus(UserControl form, string text) =>
        Walk<TextBlock>(form).Any(block => block.IsVisible && block.Text.Contains(text, StringComparison.Ordinal));

    private static void SetAccountText(UserControl form, string name, string value)
    {
        var input = (TextBox)form.FindName(name);
        input.SetCurrentValue(TextBox.TextProperty, value);
        input.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
    }

    private static void SetAccountPassword(UserControl form, string name, string value) =>
        ((PasswordBox)form.FindName(name)).Password = value;

    // Confirm only the matching native dialog on the offline probe's own UI thread.
    private static async Task ConfirmTestAccountDeletion(uint uiThread)
    {
        const int yes = 6;
        const uint command = 0x0111;
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(5))
        {
            bool clicked = false;
            EnumThreadWindows(uiThread, (window, _) =>
            {
                var title = new StringBuilder(32);
                GetWindowText(window, title, title.Capacity);
                if (title.ToString() != "删除用户") return true;
                var button = GetDlgItem(window, yes);
                clicked = button != 0 && PostMessage(window, command, yes, button);
                return !clicked;
            }, 0);
            if (clicked) return;
            await Task.Delay(50);
        }
        throw new InvalidOperationException("The native delete confirmation did not open for the offline test.");
    }

    private delegate bool EnumerateWindow(nint window, nint parameter);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint threadId, EnumerateWindow callback, nint parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, StringBuilder text, int capacity);

    [DllImport("user32.dll")]
    private static extern nint GetDlgItem(nint window, int id);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(nint window, uint message, nint word, nint data);
}
