using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;

namespace VRCFT.PicoSpacePro.CalibrationStudio;

public static class Program
{
    private static int _crashReported;

    [STAThread]
    public static void Main(string[] args)
    {
        var applyArgs = StudioSelfUpdateService.TryParseApplyArgs(args);
        if (applyArgs != null)
        {
            RunApplyUpdate(applyArgs);
            return;
        }

        var cleanupArgs = StudioSelfUpdateService.TryParseCleanupArgs(args);
        _ = Task.Run(() => StudioSelfUpdateService.CleanupAfterUpdate(
            cleanupArgs, Environment.ProcessPath, StudioSelfUpdateService.DefaultUpdatesDirectory));

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                ReportAndShowCrash(ex, "appdomain-unhandled");
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            StudioCrashReporter.WriteReport(e.Exception, "task-unobserved");
            e.SetObserved();
        };

        try
        {
            var app = new Application
            {
                ShutdownMode = ShutdownMode.OnMainWindowClose
            };
            app.DispatcherUnhandledException += (_, e) =>
            {
                ReportAndShowCrash(e.Exception, "dispatcher-unhandled");
                e.Handled = true;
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

    private static void RunApplyUpdate(ApplyUpdateArgs applyArgs)
    {
        string sourceExe = Environment.ProcessPath ?? "";
        var result = StudioSelfUpdateService.ApplyUpdate(applyArgs, sourceExe);
        if (result.Succeeded)
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = applyArgs.TargetExePath,
                    WorkingDirectory = Path.GetDirectoryName(applyArgs.TargetExePath) ?? "",
                    UseShellExecute = false
                };
                foreach (string arg in StudioSelfUpdateService.BuildCleanupArguments(applyArgs.StagingDirectory, result.BackupExePath))
                    startInfo.ArgumentList.Add(arg);
                Process.Start(startInfo);
                Environment.ExitCode = 0;
                return;
            }
            catch (Exception ex)
            {
                StudioCrashReporter.WriteReport(ex, "self-update-relaunch");
                ShowUpdateError(ex.Message, rolledBack: false, relaunchOnly: true);
                Environment.ExitCode = 1;
                return;
            }
        }

        StudioCrashReporter.WriteReport(new IOException(result.ErrorMessage ?? "Self-update failed."), "self-update-apply");
        ShowUpdateError(result.ErrorMessage, result.RolledBack, relaunchOnly: false);
        Environment.ExitCode = 1;
    }

    private static void ShowUpdateError(string? detail, bool rolledBack, bool relaunchOnly)
    {
        bool zh = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
        string title = zh ? "PICO Tracking Studio 更新失败" : "PICO Tracking Studio Update Failed";
        string message = relaunchOnly
            ? zh
                ? $"新版本已替换完成，但自动重启失败：\n{detail}\n\n请手动重新打开 PspCalibrationStudio.exe。"
                : $"The new version was installed, but automatic restart failed:\n{detail}\n\nPlease open PspCalibrationStudio.exe manually."
            : zh
                ? $"未能完成 Studio 自动更新：\n{detail}\n\n" +
                  (rolledBack
                      ? "已自动恢复原版本程序。你可以稍后重试，或从 GitHub Releases 手动下载压缩包覆盖。"
                      : "原程序未完成替换。请从 GitHub Releases 手动下载压缩包覆盖。")
                : $"Could not finish updating Studio:\n{detail}\n\n" +
                  (rolledBack
                      ? "Your previous version has been restored. Retry later or download the ZIP from GitHub Releases."
                      : "Please download the release ZIP manually from GitHub Releases.");
        try
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Non-interactive session; crash.log already captured details.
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
