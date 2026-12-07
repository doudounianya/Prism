#if MOTIONBENCH
using ProductApplication = Company.MotionBench.Shell.App;
#elif FLYSCAN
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
#if FLYSCAN || MOTIONBENCH
        try
        {
            application.InitializeComponent();
            return application.Run();
        }
        catch (Exception error) when (error is System.IO.IOException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
#if MOTIONBENCH
            const string title = "两轴运动测试台启动失败";
#else
            const string title = "飞拍启动失败";
#endif
            System.Windows.MessageBox.Show(error.Message, title, System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            return 1;
        }
#else
        application.InitializeComponent();
        return application.Run();
#endif
    }
}
