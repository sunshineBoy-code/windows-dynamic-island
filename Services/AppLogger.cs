using System.IO;
using System.Text;

namespace DynamicIsland.Services;

/// <summary>
/// 轻量本地循环日志与原子文件写入工具（单文件上限 2MB，自动轮转保留 1 份历史）。
/// </summary>
public static class AppLogger
{
    private const long MaxLogBytes = 2 * 1024 * 1024;
    private static readonly object LogLock = new();

    public static string LogDirectory => Path.Combine(SettingsService.DataDirectory, "logs");
    public static string LogFilePath => Path.Combine(LogDirectory, "pillux.log");

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(LogDirectory);
                RotateIfNeeded();
                var sb = new StringBuilder();
                sb.Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("] [").Append(level).Append("] ").AppendLine(message);
                if (ex != null)
                {
                    sb.AppendLine(ex.ToString());
                }
                File.AppendAllText(LogFilePath, sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // 日志自身失败不影响主流程
        }
    }

    private static void RotateIfNeeded()
    {
        try
        {
            var fi = new FileInfo(LogFilePath);
            if (!fi.Exists || fi.Length < MaxLogBytes) return;
            var backup = LogFilePath + ".1";
            File.Move(LogFilePath, backup, overwrite: true);
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>
    /// 原子写入文本文件：先写同目录 .tmp 文件再覆盖目标路径，防止断电或强杀导致 JSON 损坏。
    /// </summary>
    public static void AtomicWriteText(string targetPath, string content)
    {
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmpPath, content, Encoding.UTF8);
            File.Move(tmpPath, targetPath, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tmpPath)) File.Delete(tmpPath);
            }
            catch
            {
                // ignore
            }
        }
    }
}
