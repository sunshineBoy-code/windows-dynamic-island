using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace DynamicIsland.Services;

public sealed class AiActivityStep
{
    public string Icon { get; init; } = "⚙";
    public string Description { get; init; } = string.Empty;
    public string TimeLabel { get; init; } = string.Empty;
}

public sealed class AiSessionInfo
{
    public string Provider { get; init; } = string.Empty; // Antigravity / Claude Code / Codex / Cursor / Windsurf / VS Code
    public string ProviderColorHex { get; init; } = "#007AFF";
    public string Title { get; init; } = string.Empty;
    public string StatusLabel { get; init; } = "空闲";
    public bool IsActive { get; init; }
    public string ElapsedLabel { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public DateTime LastUpdatedUtc { get; init; }
    public List<string> RecentFiles { get; init; } = [];
    public List<AiActivityStep> Steps { get; init; } = [];
}

/// <summary>
/// 多 AI 编程助手实时会话监控：支持 Antigravity、Claude Code、Codex、Cursor、Windsurf、Trae、VS Code。
/// </summary>
public static class AiMonitorService
{
    private sealed record CachedTranscript(DateTime LastWriteUtc, long FileLength, string Title, List<AiActivityStep> Steps, List<string> RecentFiles);
    private static readonly ConcurrentDictionary<string, CachedTranscript> TranscriptCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly (string ProcName, string DisplayName, string ColorHex)[] KnownAiIdes =
    [
        ("Antigravity", "Antigravity", "#38BDF8"),
        ("Cursor", "Cursor", "#8B5CF6"),
        ("Windsurf", "Windsurf", "#10B981"),
        ("Trae", "Trae", "#F97316"),
        ("claude", "Claude Code", "#D97706"),
        ("codex", "Codex CLI", "#0EA5E9"),
        ("Code", "VS Code", "#007AFF"),
        ("Code - Insiders", "VS Code Insiders", "#14B8A6")
    ];

    public static List<AiSessionInfo> ScanSessions()
    {
        var sessions = new List<AiSessionInfo>();
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // 1. 扫描 Antigravity 会话日志 (~/.gemini/antigravity/brain/<id>/.system_generated/logs/transcript.jsonl)
        ScanAntigravitySessions(userProfile, sessions);

        // 2. 扫描 Claude Code 会话日志 (~/.claude/projects/*/*.jsonl)
        ScanJsonlProvider(
            Path.Combine(userProfile, ".claude", "projects"),
            "Claude Code",
            "#D97706",
            "claude",
            sessions);

        // 3. 扫描 OpenAI Codex 会话日志 (~/.codex/sessions)
        ScanJsonlProvider(
            Path.Combine(userProfile, ".codex", "sessions"),
            "Codex CLI",
            "#0EA5E9",
            "codex",
            sessions);

        // 4. 补充正在运行的 AI IDE / 终端进程状态
        ScanRunningAiProcesses(sessions);

        return sessions
            .OrderByDescending(s => s.IsActive)
            .ThenByDescending(s => s.LastUpdatedUtc)
            .Take(8)
            .ToList();
    }

    private static void ScanAntigravitySessions(string userProfile, List<AiSessionInfo> target)
    {
        var brainDir = Path.Combine(userProfile, ".gemini", "antigravity", "brain");
        if (!Directory.Exists(brainDir)) return;

        try
        {
            var logFiles = new List<FileInfo>();
            foreach (var convDir in Directory.EnumerateDirectories(brainDir))
            {
                var logPath = Path.Combine(convDir, ".system_generated", "logs", "transcript.jsonl");
                if (File.Exists(logPath))
                {
                    logFiles.Add(new FileInfo(logPath));
                }
            }

            foreach (var fi in logFiles.OrderByDescending(f => f.LastWriteTimeUtc).Take(3))
            {
                var age = DateTime.UtcNow - fi.LastWriteTimeUtc;
                bool isActive = age.TotalSeconds < 120;
                var (title, steps, files) = ParseRecentTranscriptLines(fi.FullName);

                target.Add(new AiSessionInfo
                {
                    Provider = "Antigravity",
                    ProviderColorHex = "#38BDF8",
                    Title = string.IsNullOrWhiteSpace(title) ? $"会话 {fi.Directory?.Parent?.Parent?.Name[..Math.Min(8, fi.Directory.Parent.Parent.Name.Length)]}" : title,
                    StatusLabel = isActive ? "进行中" : FormatAge(age),
                    IsActive = isActive,
                    ElapsedLabel = FormatElapsed(fi.CreationTimeUtc, fi.LastWriteTimeUtc),
                    ProcessName = "Antigravity",
                    LastUpdatedUtc = fi.LastWriteTimeUtc,
                    RecentFiles = files,
                    Steps = steps
                });
            }
        }
        catch
        {
            // ignore
        }
    }

    private static void ScanJsonlProvider(
        string rootDir,
        string providerName,
        string colorHex,
        string procName,
        List<AiSessionInfo> target)
    {
        if (!Directory.Exists(rootDir)) return;
        try
        {
            var files = Directory.EnumerateFiles(rootDir, "*.jsonl", SearchOption.AllDirectories)
                .Select(p => new FileInfo(p))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(2);

            foreach (var fi in files)
            {
                var age = DateTime.UtcNow - fi.LastWriteTimeUtc;
                if (age.TotalDays > 7) continue;
                bool isActive = age.TotalSeconds < 120;
                var (title, steps, recentFiles) = ParseRecentTranscriptLines(fi.FullName);

                target.Add(new AiSessionInfo
                {
                    Provider = providerName,
                    ProviderColorHex = colorHex,
                    Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(fi.Name) : title,
                    StatusLabel = isActive ? "进行中" : FormatAge(age),
                    IsActive = isActive,
                    ElapsedLabel = FormatElapsed(fi.CreationTimeUtc, fi.LastWriteTimeUtc),
                    ProcessName = procName,
                    LastUpdatedUtc = fi.LastWriteTimeUtc,
                    RecentFiles = recentFiles,
                    Steps = steps
                });
            }
        }
        catch
        {
            // ignore
        }
    }

    private static void ScanRunningAiProcesses(List<AiSessionInfo> target)
    {
        try
        {
            var existingProviders = new HashSet<string>(target.Select(t => t.Provider), StringComparer.OrdinalIgnoreCase);
            foreach (var (procName, displayName, colorHex) in KnownAiIdes)
            {
                var procs = Process.GetProcessesByName(procName);
                if (procs.Length == 0) continue;

                string windowTitle = string.Empty;
                DateTime startTime = DateTime.UtcNow;
                foreach (var p in procs)
                {
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(p.MainWindowTitle) && string.IsNullOrEmpty(windowTitle))
                            windowTitle = p.MainWindowTitle;
                        if (p.StartTime.ToUniversalTime() < startTime)
                            startTime = p.StartTime.ToUniversalTime();
                    }
                    catch { }
                    finally { p.Dispose(); }
                }

                if (existingProviders.Contains(displayName)) continue;

                target.Add(new AiSessionInfo
                {
                    Provider = displayName,
                    ProviderColorHex = colorHex,
                    Title = string.IsNullOrWhiteSpace(windowTitle) ? $"{displayName} 正在运行" : windowTitle,
                    StatusLabel = "运行中",
                    IsActive = true,
                    ElapsedLabel = FormatElapsed(startTime, DateTime.UtcNow),
                    ProcessName = procName,
                    LastUpdatedUtc = DateTime.UtcNow,
                    Steps =
                    [
                        new AiActivityStep
                        {
                            Icon = "●",
                            Description = $"检测到 {displayName} 正在后台运行（点击右上角可快速切回窗口）",
                            TimeLabel = DateTime.Now.ToString("HH:mm")
                        }
                    ]
                });
            }
        }
        catch
        {
            // ignore
        }
    }

    private static (string Title, List<AiActivityStep> Steps, List<string> RecentFiles) ParseRecentTranscriptLines(string filePath)
    {
        try
        {
            var fi = new FileInfo(filePath);
            if (TranscriptCache.TryGetValue(filePath, out var cached)
                && cached.LastWriteUtc == fi.LastWriteTimeUtc
                && cached.FileLength == fi.Length)
            {
                return (cached.Title, cached.Steps, cached.RecentFiles);
            }

            var steps = new List<AiActivityStep>();
            var files = new List<string>();
            string title = string.Empty;

            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long len = fs.Length;
            long offset = Math.Max(0, len - 49152);
            fs.Seek(offset, SeekOrigin.Begin);
            using var reader = new StreamReader(fs);
            var tail = reader.ReadToEnd();

            var lines = tail.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            for (int i = lines.Length - 1; i >= 0 && steps.Count < 8; i--)
            {
                var line = lines[i].Trim();
                if (!line.StartsWith('{')) continue;

                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;

                    var timeLabel = DateTime.Now.ToString("HH:mm");
                    if (root.TryGetProperty("timestamp", out var tsEl) && DateTime.TryParse(tsEl.GetString(), out var parsedTs))
                    {
                        timeLabel = parsedTs.ToLocalTime().ToString("HH:mm");
                    }

                    string? summary = ExtractSummary(root, files);
                    if (!string.IsNullOrWhiteSpace(summary))
                    {
                        if (string.IsNullOrEmpty(title)) title = summary;
                        steps.Add(new AiActivityStep
                        {
                            Icon = summary.Contains("命令") || summary.Contains("run_") ? "⚡" : "🔧",
                            Description = summary.Length > 52 ? summary[..52] + "…" : summary,
                            TimeLabel = timeLabel
                        });
                    }
                }
                catch { }
            }

            if (steps.Count == 0)
            {
                steps.Add(new AiActivityStep { Icon = "✦", Description = "会话已就绪，等待下一步操作", TimeLabel = DateTime.Now.ToString("HH:mm") });
            }

            var distinctFiles = files.Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToList();
            if (TranscriptCache.Count > 30) TranscriptCache.Clear();
            TranscriptCache[filePath] = new CachedTranscript(fi.LastWriteTimeUtc, fi.Length, title, steps, distinctFiles);
            return (title, steps, distinctFiles);
        }
        catch
        {
            return (string.Empty, [new AiActivityStep { Icon = "✦", Description = "会话已就绪", TimeLabel = DateTime.Now.ToString("HH:mm") }], []);
        }
    }

    private static string? ExtractSummary(JsonElement root, List<string> files)
    {
        if (root.TryGetProperty("tool_name", out var tn))
        {
            var name = tn.GetString() ?? "";
            if (root.TryGetProperty("toolSummary", out var ts) && !string.IsNullOrWhiteSpace(ts.GetString()))
                return ts.GetString();
            return $"调用工具: {name}";
        }

        if (root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
        {
            var name = n.GetString() ?? "";
            if (root.TryGetProperty("arguments", out var argsEl))
            {
                var rawArgs = argsEl.ToString();
                TryCaptureFileName(rawArgs, files);
            }
            return name switch
            {
                "edit_file" or "write_file" => $"编辑文件 ({(files.Count > 0 ? files[^1] : "代码")})",
                "run_command" => "运行终端命令",
                "read_file" => $"读取文件 ({(files.Count > 0 ? files[^1] : "源码")})",
                "search_web" => "联网检索资料",
                _ => $"执行: {name}"
            };
        }

        if (root.TryGetProperty("content", out var contentEl) && contentEl.ValueKind == JsonValueKind.String)
        {
            var text = contentEl.GetString()?.Replace("\r", " ").Replace("\n", " ").Trim();
            if (!string.IsNullOrWhiteSpace(text) && text.Length > 4 && !text.StartsWith('<'))
            {
                return text;
            }
        }

        return null;
    }

    private static void TryCaptureFileName(string raw, List<string> files)
    {
        int idx = raw.IndexOf(".cs", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) idx = raw.IndexOf(".xaml", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) idx = raw.IndexOf(".ts", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) idx = raw.IndexOf(".py", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) idx = raw.IndexOf(".swift", StringComparison.OrdinalIgnoreCase);
        if (idx <= 0) return;

        int start = idx;
        while (start > 0 && raw[start - 1] is not ('\\' or '/' or '"' or '\'' or ' '))
        {
            start--;
        }
        int end = idx;
        while (end < raw.Length && raw[end] is not ('"' or '\'' or ',' or '}' or ' '))
        {
            end++;
        }
        if (end > start)
        {
            var fn = raw[start..end];
            if (fn.Length is >= 3 and <= 40) files.Add(fn);
        }
    }

    public static void FocusProviderWindow(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return;
        try
        {
            foreach (var p in Process.GetProcessesByName(processName))
            {
                try
                {
                    if (p.MainWindowHandle != 0)
                    {
                        NativeInterop.BringWindowToFront(p.MainWindowHandle);
                        return;
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }
    }

    private static string FormatAge(TimeSpan age)
    {
        if (age.TotalMinutes < 1) return "刚刚";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes}分钟前";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours}小时前";
        return $"{(int)age.TotalDays}天前";
    }

    private static string FormatElapsed(DateTime startUtc, DateTime endUtc)
    {
        var span = endUtc - startUtc;
        if (span.TotalSeconds < 0) span = TimeSpan.Zero;
        return $"{(int)span.TotalMinutes:D2}:{span.Seconds:D2}";
    }
}
