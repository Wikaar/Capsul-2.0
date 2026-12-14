using System.IO;
using System.Windows;
using System.Windows.Threading;
using Capsule.Infrastructure;

namespace Capsule.Desktop;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Without a handler, an exception that escapes a UI event handler (for example a settings file
        // that cannot be written) closes Capsule without a word. Log it and keep the window open.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        // An exception on a background thread still ends the process, but is at least logged.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception) WriteCrashLog(exception);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteCrashLog(args.Exception);
            args.SetObserved();
        };
        base.OnStartup(e);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog(e.Exception);
        MessageBox.Show(e.Exception.Message, "Capsule", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    private static readonly object CrashLogLock = new();

    private static void WriteCrashLog(Exception exception)
    {
        lock (CrashLogLock)
        try
        {
            Directory.CreateDirectory(UserDataPaths.Logs);
            File.AppendAllText(Path.Combine(UserDataPaths.Logs, "errors.log"),
                $"[{DateTimeOffset.Now:O}] {exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { }
    }
}
