using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace ReskyGenshinWidget;

public partial class App : Application
{
    private static Mutex? _singleInstanceMutex;
    private Window? _window;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SwShowNoActivate = 4;

    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log("AppDomain", e.ExceptionObject as Exception);
        UnhandledException += (_, e) => Log("XamlUnhandled", e.Exception);

        try
        {
            InitializeComponent();
        }
        catch (Exception ex)
        {
            Log("InitializeComponent", ex);
            throw;
        }
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        _singleInstanceMutex = new Mutex(true, @"Local\ReskyGenshinWidget.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            ActivateExistingInstance();
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Exit();
            return;
        }

        try
        {
            var store = new Services.SettingsStore();
            var firstRun = !store.Exists;
            var settings = store.Load();
            if (firstRun && Services.AppInfo.IsPortable)
            {
                // 便携版默认不写开机启动；用户仍可在设置里手动开启。
                settings.StartWithWindows = false;
                store.TrySave(settings, out _);
            }
            await Services.DeviceFingerprintService.InitializeAsync(settings.DeviceId);
            if (!string.Equals(settings.DeviceId, Services.DeviceFingerprintService.DeviceId, StringComparison.Ordinal))
            {
                settings.DeviceId = Services.DeviceFingerprintService.DeviceId;
                store.TrySave(settings, out _);
            }

            _window = new MainWindow();
            _window.Activate();
        }
        catch (Exception ex)
        {
            Log("OnLaunched", ex);
            throw;
        }
    }

    private static void ActivateExistingInstance()
    {
        try
        {
            var current = Environment.ProcessId;
            foreach (var process in Process.GetProcessesByName("ReskyGenshinWidget"))
            {
                using (process)
                {
                    if (process.Id == current || process.MainWindowHandle == IntPtr.Zero)
                    {
                        continue;
                    }

                    _ = ShowWindow(process.MainWindowHandle, SwShowNoActivate);
                    _ = SetForegroundWindow(process.MainWindowHandle);
                }
            }
        }
        catch
        {
            // 第二个实例只需要退出，激活失败不影响单实例约束。
        }
    }

    private static void Log(string stage, Exception? ex)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "crash.log");
            File.AppendAllText(
                path,
                $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {stage}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // 日志失败不能再影响启动流程。
        }
    }
}
