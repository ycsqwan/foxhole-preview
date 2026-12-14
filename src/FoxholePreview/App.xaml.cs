using System.Windows;
using System.Windows.Threading;
using FoxholePreview.Interop;
using FoxholePreview.Model;

namespace FoxholePreview;

public partial class App : Application
{
    private const string MutexName = "FoxholePreview.SingleInstance";

    private Mutex? _instanceMutex;

    public static AppSettings Settings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            ActivateExistingInstance();
            Shutdown();
            return;
        }

        Settings = AppSettings.Load();

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                MessageBox.Show(ex.ToString(), AppInfo.Name + " 出错", MessageBoxButton.OK, MessageBoxImage.Error);
        };

        var window = new MainWindow(Settings);
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _instanceMutex?.ReleaseMutex();
            _instanceMutex?.Dispose();
        }
        catch
        {
            // ignore
        }

        base.OnExit(e);
    }

    private static void ActivateExistingInstance()
    {
        IntPtr found = IntPtr.Zero;

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd)) return true;
            if (NativeMethods.GetWindowTitle(hwnd) != AppInfo.Name) return true;

            // Preview windows share the app name but are WS_EX_TOOLWINDOW; skip them.
            long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0) return true;

            found = hwnd;
            return false;
        }, IntPtr.Zero);

        if (found == IntPtr.Zero) return;

        NativeMethods.ShowWindow(found, NativeMethods.SW_RESTORE);
        NativeMethods.SetForegroundWindow(found);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message + "\n\n" + e.Exception.StackTrace, AppInfo.Name + " 出错",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}

