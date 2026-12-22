using System.Globalization;
using System.Windows;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;

namespace VRCFT.PicoSpacePro.CalibrationStudio;

public static class Program
{
    private static int _crashReported;

    [STAThread]
    public static void Main()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                ReportAndShowCrash(ex, "appdomain-unhandled");
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            StudioCrashReporter.WriteReport(args.Exception, "task-unobserved");
            args.SetObserved();
        };

        try
        {
            var app = new Application
            {
                ShutdownMode = ShutdownMode.OnMainWindowClose
            };
            app.DispatcherUnhandledException += (_, args) =>
            {
                ReportAndShowCrash(args.Exception, "dispatcher-unhandled");
                args.Handled = true;
                Environment.ExitCode = 1;
                app.Shutdown(1);
            };

            var controller = new StudioController();
            app.Run(controller.MainWindow);
        }
        catch (Exception ex)
        {
            ReportAndShowCrash(ex, "startup");
            Environment.ExitCode = 1;
        }
    }

    internal static void ReportAndShowCrash(Exception exception, string context)
    {
        string? logPath = StudioCrashReporter.WriteReport(exception, context);
        if (Interlocked.Exchange(ref _crashReported, 1) != 0) return;
        bool zh = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
        string title = zh ? "PICO Tracking Studio 启动错误" : "PICO Tracking Studio Error";
        string message = StudioCrashReporter.FormatUserMessage(exception, logPath, zh);
        try
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Native dialog unavailable (e.g. non-interactive session); crash.log already recorded.
        }
    }
}
