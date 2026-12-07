#if FLYSCAN
using ProductApplication = Company.FlyScan.Shell.App;
#else
using ProductApplication = Company.PlcHmi.Shell.App;
#endif

namespace Company.Shell;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var application = new ProductApplication();
#if FLYSCAN
        try
        {
            application.InitializeComponent();
            return application.Run();
        }
        catch (Exception error) when (error is System.IO.IOException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            System.Windows.MessageBox.Show(error.Message, "飞拍启动失败", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            return 1;
        }
#else
        application.InitializeComponent();
        return application.Run();
#endif
    }
}
