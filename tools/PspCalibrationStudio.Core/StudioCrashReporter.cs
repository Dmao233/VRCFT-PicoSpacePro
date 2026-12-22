using System.Runtime.InteropServices;
using System.Text;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

/// <summary>
/// Writes unhandled startup/runtime crash details to a local log file without ever throwing a secondary exception,
/// and formats a concise bilingual error message for native Windows dialogs.
/// </summary>
public static class StudioCrashReporter
{
    public const string LogFileName = "crash.log";

    public static string DefaultLogDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PspCalibrationStudio");

    public static string? WriteReport(Exception exception, string context, string? logDirectory = null)
    {
        try
        {
            string dir = string.IsNullOrWhiteSpace(logDirectory) ? DefaultLogDirectory : logDirectory;
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, LogFileName);
            DateTimeOffset nowUtc = DateTimeOffset.UtcNow;
            DateTimeOffset nowLocal = DateTimeOffset.Now;
            var sb = new StringBuilder();
            sb.AppendLine("================================================================");
            sb.AppendLine($"UTC Time    : {nowUtc:O}");
            sb.AppendLine($"Local Time  : {nowLocal:yyyy-MM-dd HH:mm:ss zzz}");
            sb.AppendLine($"Studio      : v{CalibrationConstants.StudioVersion}");
            sb.AppendLine($"Context     : {context}");
            sb.AppendLine($"OS          : {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
            sb.AppendLine($"Runtime     : {RuntimeInformation.FrameworkDescription}");
            sb.AppendLine($"Exception   : {exception.GetType().FullName}: {exception.Message}");
            sb.AppendLine(exception.ToString());
            sb.AppendLine();
            File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
            return path;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    public static string FormatUserMessage(Exception exception, string? logPath, bool zh)
    {
        string summary = string.IsNullOrWhiteSpace(exception.Message)
            ? exception.GetType().Name
            : $"{exception.GetType().Name}: {exception.Message}";
        if (zh)
        {
            string logLine = logPath != null
                ? $"详细崩溃日志已保存至：\n{logPath}"
                : "（未能写入崩溃日志，请检查本机临时目录或权限设置）";
            return $"PICO Tracking Studio 启动或运行遇到异常：\n{summary}\n\n{logLine}\n\n常见排查建议：\n"
                 + "1. 右键 PspCalibrationStudio.exe → 属性，若底部有「解除锁定」请勾选并确定；\n"
                 + "2. 检查 Windows Defender 或杀毒软件是否拦截了程序解压；\n"
                 + "3. 确认系统已安装 Microsoft Edge WebView2 Runtime。";
        }
        string enLogLine = logPath != null
            ? $"Crash log saved to:\n{logPath}"
            : "(Could not write crash.log — check folder permissions.)";
        return $"PICO Tracking Studio encountered an unexpected error:\n{summary}\n\n{enLogLine}\n\nTroubleshooting:\n"
             + "1. Right-click PspCalibrationStudio.exe -> Properties and check 'Unblock' if shown;\n"
             + "2. Verify Windows Defender or antivirus software is not blocking self-extraction;\n"
             + "3. Ensure Microsoft Edge WebView2 Runtime is installed.";
    }
}
