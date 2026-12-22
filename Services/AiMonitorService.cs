using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace DynamicIsland.Services;

public sealed class AiChecklistStep
{
    private static readonly SolidColorBrush DoneBrush = Freeze(Color.FromRgb(52, 211, 153));
    private static readonly SolidColorBrush ActiveBrush = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush FailedBrush = Freeze(Color.FromRgb(248, 113, 113));
    private static readonly SolidColorBrush PendingBrush = Freeze(Color.FromRgb(142, 142, 147));

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public int Index { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Status { get; init; } = "pending"; // done | in_progress | pending | skipped | failed

    public string NumberedTitle => $"{Index}. {Title}";
    public bool IsInProgress => Status == "in_progress";
    public bool IsDone => Status == "done";

    public string StatusGlyph => Status switch
    {
        "done" => "✓",
        "in_progress" => "◉",
        "failed" => "!",
        "skipped" => "−",
        _ => "○"
    };

    public SolidColorBrush GlyphBrush => Status switch
    {
        "done" => DoneBrush,
        "in_progress" => ActiveBrush,
        "failed" => FailedBrush,
        _ => PendingBrush
    };
}

public sealed class AiActivityStep
{
    public string Icon { get; init; } = "🛠";
    public string Description { get; init; } = string.Empty;
    public string TimeLabel { get; init; } = string.Empty;
}

public sealed class AiSessionInfo
{
    private static readonly SolidColorBrush ActiveDotBrush = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush IdleDotBrush = Freeze(Color.FromRgb(52, 211, 153));

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public string SessionId { get; init; } = string.Empty;
    public string Provider { get; init; } = string.Empty;
    public string ProviderColorHex { get; init; } = "#38BDF8";
    public string ProjectName { get; init; } = string.Empty;
    public string ModelName { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string ShortPillTitle { get; init; } = string.Empty;
    public string StatusLabel { get; init; } = "空闲";
    public bool IsActive { get; init; }
    public string ElapsedLabel { get; init; } = "00:00";
    public string TokenCacheLabel { get; init; } = string.Empty;
    public string CurrentActionLabel { get; init; } = string.Empty;
    public string LatestThinking { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public DateTime LastUpdatedUtc { get; init; }
    public List<string> ChangedFiles { get; init; } = [];
    public List<string> RecentFiles { get; init; } = [];
    public List<AiChecklistStep> Checklist { get; init; } = [];
    public List<AiActivityStep> Steps { get; init; } = [];
    public bool IsSelected { get; set; }

    public bool HasThinking => !string.IsNullOrWhiteSpace(LatestThinking);
    public bool HasChecklist => Checklist.Count > 0;
    public int CompletedChecklistCount => Checklist.Count(x => x.IsDone);
    public int TotalChecklistCount => Checklist.Count;
    public string ProgressRatioText => TotalChecklistCount > 0 ? $"{CompletedChecklistCount}/{TotalChecklistCount}" : string.Empty;
    public double ProgressFraction => TotalChecklistCount > 0 ? Math.Clamp((double)CompletedChecklistCount / TotalChecklistCount, 0.0, 1.0) : 0.0;
    public List<string> DisplayFiles => ChangedFiles.Count > 0 ? ChangedFiles : RecentFiles;
    public int ChangedFilesCount => DisplayFiles.Count;

    public string Subtitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(ProjectName) && !string.IsNullOrWhiteSpace(ModelName))
                return $"{ProjectName} · {ModelName}";
            if (!string.IsNullOrWhiteSpace(ModelName))
                return $"{Provider} · {ModelName}";
            if (!string.IsNullOrWhiteSpace(ProjectName))
                return $"{ProjectName} · {Provider}";
            return Provider;
        }
    }

    public SolidColorBrush StatusDotBrush => IsActive ? ActiveDotBrush : IdleDotBrush;
}

/// <summary>
/// 多 AI 编程助手实时会话监控：支持 Antigravity、Claude Code、Codex、Cursor、Windsurf、Trae、VS Code。
/// 深度解析任务标题、模型名、Token/缓存占比、步骤进度清单、思考过程、改动文件与工具时间线。
/// </summary>
public static partial class AiMonitorService
{
    private sealed record ParsedTranscript(
        DateTime LastWriteUtc,
        long FileLength,
        string ProjectName,
        string ModelName,
        string Title,
        string ShortPillTitle,
        string TokenCacheLabel,
        string CurrentActionLabel,
        string LatestThinking,
        DateTime SessionStartUtc,
        List<string> ChangedFiles,
        List<string> RecentFiles,
        List<AiChecklistStep> Checklist,
        List<AiActivityStep> Steps);

    private static readonly ConcurrentDictionary<string, ParsedTranscript> TranscriptCache = new(StringComparer.OrdinalIgnoreCase);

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

    [GeneratedRegex(@"<USER_REQUEST>\s*(.*?)\s*</USER_REQUEST>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex UserRequestRegex();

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
            var logFiles = new List<(FileInfo File, string ConvId)>();
            foreach (var convDir in Directory.EnumerateDirectories(brainDir))
            {
                var logPath = Path.Combine(convDir, ".system_generated", "logs", "transcript.jsonl");
                if (File.Exists(logPath))
                {
                    logFiles.Add((new FileInfo(logPath), Path.GetFileName(convDir)));
                }
            }

            foreach (var (fi, convId) in logFiles.OrderByDescending(f => f.File.LastWriteTimeUtc).Take(4))
            {
                var age = DateTime.UtcNow - fi.LastWriteTimeUtc;
                bool isActive = age.TotalSeconds < 120;
                var parsed = ParseTranscriptFile(fi);

                var fallbackTitle = $"会话 {convId[..Math.Min(8, convId.Length)]}";
                var title = string.IsNullOrWhiteSpace(parsed.Title) ? fallbackTitle : parsed.Title;
                var pill = string.IsNullOrWhiteSpace(parsed.ShortPillTitle) ? Truncate(title, 14) : parsed.ShortPillTitle;

                target.Add(new AiSessionInfo
                {
                    SessionId = convId,
                    Provider = "Antigravity",
                    ProviderColorHex = "#38BDF8",
                    ProjectName = parsed.ProjectName,
                    ModelName = string.IsNullOrWhiteSpace(parsed.ModelName) ? "Gemini" : parsed.ModelName,
                    Title = title,
                    ShortPillTitle = pill,
                    StatusLabel = isActive ? "进行中" : FormatAge(age),
                    IsActive = isActive,
                    ElapsedLabel = FormatElapsed(parsed.SessionStartUtc, isActive ? DateTime.UtcNow : fi.LastWriteTimeUtc),
                    TokenCacheLabel = parsed.TokenCacheLabel,
                    CurrentActionLabel = parsed.CurrentActionLabel,
                    LatestThinking = parsed.LatestThinking,
                    ProcessName = "Antigravity",
                    LastUpdatedUtc = fi.LastWriteTimeUtc,
                    ChangedFiles = parsed.ChangedFiles,
                    RecentFiles = parsed.RecentFiles,
                    Checklist = parsed.Checklist,
                    Steps = parsed.Steps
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
                var parsed = ParseTranscriptFile(fi);

                var fallbackTitle = Path.GetFileNameWithoutExtension(fi.Name);
                var title = string.IsNullOrWhiteSpace(parsed.Title) ? fallbackTitle : parsed.Title;
                var pill = string.IsNullOrWhiteSpace(parsed.ShortPillTitle) ? Truncate(title, 14) : parsed.ShortPillTitle;

                target.Add(new AiSessionInfo
                {
                    SessionId = fi.FullName,
                    Provider = providerName,
                    ProviderColorHex = colorHex,
                    ProjectName = string.IsNullOrWhiteSpace(parsed.ProjectName) ? (fi.Directory?.Name ?? "") : parsed.ProjectName,
                    ModelName = parsed.ModelName,
                    Title = title,
                    ShortPillTitle = pill,
                    StatusLabel = isActive ? "进行中" : FormatAge(age),
                    IsActive = isActive,
                    ElapsedLabel = FormatElapsed(parsed.SessionStartUtc, isActive ? DateTime.UtcNow : fi.LastWriteTimeUtc),
                    TokenCacheLabel = parsed.TokenCacheLabel,
                    CurrentActionLabel = parsed.CurrentActionLabel,
                    LatestThinking = parsed.LatestThinking,
                    ProcessName = procName,
                    LastUpdatedUtc = fi.LastWriteTimeUtc,
                    ChangedFiles = parsed.ChangedFiles,
                    RecentFiles = parsed.RecentFiles,
                    Checklist = parsed.Checklist,
                    Steps = parsed.Steps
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

                var title = string.IsNullOrWhiteSpace(windowTitle) ? $"{displayName} 正在运行" : windowTitle;
                target.Add(new AiSessionInfo
                {
                    SessionId = $"proc:{procName}",
                    Provider = displayName,
                    ProviderColorHex = colorHex,
                    ProjectName = displayName,
                    ModelName = "运行中",
                    Title = title,
                    ShortPillTitle = Truncate(displayName, 14),
                    StatusLabel = "运行中",
                    IsActive = true,
                    ElapsedLabel = FormatElapsed(startTime, DateTime.UtcNow),
                    CurrentActionLabel = "后台运行",
                    ProcessName = procName,
                    LastUpdatedUtc = DateTime.UtcNow,
                    Steps =
                    [
                        new AiActivityStep
                        {
                            Icon = "●",
                            Description = $"检测到 {displayName} 正在运行（点击右上角「切回窗口」快速聚焦）",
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

    private static ParsedTranscript ParseTranscriptFile(FileInfo fi)
    {
        if (TranscriptCache.TryGetValue(fi.FullName, out var cached)
            && cached.LastWriteUtc == fi.LastWriteTimeUtc
            && cached.FileLength == fi.Length)
        {
            return cached;
        }

        if (TranscriptCache.Count > 40)
        {
            foreach (var staleKey in TranscriptCache.OrderBy(kv => kv.Value.LastWriteUtc).Take(16).Select(kv => kv.Key).ToList())
            {
                TranscriptCache.TryRemove(staleKey, out _);
            }
        }

        string projectName = string.Empty;
        string modelName = string.Empty;
        string latestFocus = string.Empty;
        string firstUserPrompt = string.Empty;
        string latestUserPrompt = string.Empty;
        string tokenCacheLabel = string.Empty;
        string currentActionLabel = string.Empty;
        string latestThinking = string.Empty;
        DateTime sessionStartUtc = fi.CreationTimeUtc;
        bool hasStartTs = false;

        var changedFiles = new List<string>();
        var recentFiles = new List<string>();
        var checklist = new List<AiChecklistStep>();
        var timeline = new List<AiActivityStep>();

        try
        {
            using var fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long len = fs.Length;
            var linesToParse = new List<string>();

            // 若文件大于 256KB，先读取头部 6KB 拿到首个用户请求与会话开始时间
            const long tailBytes = 262144;
            if (len > tailBytes)
            {
                var headBuf = new byte[6144];
                int readHead = fs.Read(headBuf, 0, headBuf.Length);
                var headStr = System.Text.Encoding.UTF8.GetString(headBuf, 0, readHead);
                foreach (var hl in headStr.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var trimmed = hl.Trim();
                    if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
                        linesToParse.Add(trimmed);
                }

                fs.Seek(len - tailBytes, SeekOrigin.Begin);
                using var reader = new StreamReader(fs);
                // 丢弃第一条可能被截断的残行
                reader.ReadLine();
                var tail = reader.ReadToEnd();
                foreach (var tl in tail.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var trimmed = tl.Trim();
                    if (trimmed.StartsWith('{')) linesToParse.Add(trimmed);
                }
            }
            else
            {
                using var reader = new StreamReader(fs);
                var all = reader.ReadToEnd();
                foreach (var l in all.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var trimmed = l.Trim();
                    if (trimmed.StartsWith('{')) linesToParse.Add(trimmed);
                }
            }

            foreach (var line in linesToParse)
            {
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;

                    DateTime? lineUtc = TryReadTimestamp(root);
                    if (lineUtc.HasValue && !hasStartTs)
                    {
                        sessionStartUtc = lineUtc.Value;
                        hasStartTs = true;
                    }
                    var timeLabel = (lineUtc?.ToLocalTime() ?? DateTime.Now).ToString("HH:mm");

                    string? typeStr = root.TryGetProperty("type", out var tEl) && tEl.ValueKind == JsonValueKind.String
                        ? tEl.GetString()
                        : null;

                    // --- Antigravity USER_INPUT ---
                    if (string.Equals(typeStr, "USER_INPUT", StringComparison.OrdinalIgnoreCase))
                    {
                        if (root.TryGetProperty("content", out var cEl) && cEl.ValueKind == JsonValueKind.String)
                        {
                            var prompt = ExtractUserRequestText(cEl.GetString() ?? "");
                            if (!string.IsNullOrWhiteSpace(prompt))
                            {
                                if (string.IsNullOrEmpty(firstUserPrompt)) firstUserPrompt = prompt;
                                latestUserPrompt = prompt;
                            }
                        }
                        continue;
                    }

                    // --- Antigravity PLANNER_RESPONSE ---
                    if (string.Equals(typeStr, "PLANNER_RESPONSE", StringComparison.OrdinalIgnoreCase))
                    {
                        if (root.TryGetProperty("model", out var mEl) && mEl.ValueKind == JsonValueKind.String)
                        {
                            var formatted = FormatModelName(mEl.GetString() ?? "");
                            if (!string.IsNullOrWhiteSpace(formatted)) modelName = formatted;
                        }

                        long inTok = TryGetInt64(root, "input_tokens");
                        long cacheTok = TryGetInt64(root, "cache_read_tokens");
                        if (inTok > 0 || cacheTok > 0)
                        {
                            tokenCacheLabel = FormatTokenCache(inTok, cacheTok);
                        }

                        if (root.TryGetProperty("thinking", out var thEl) && thEl.ValueKind == JsonValueKind.String)
                        {
                            var th = thEl.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(th)) latestThinking = th;
                        }

                        if (root.TryGetProperty("tool_calls", out var tcEl) && tcEl.ValueKind == JsonValueKind.Array)
                        {
                            var turnActions = new List<string>();
                            bool turnHasCommand = false;
                            bool turnHasFileOp = false;

                            foreach (var tc in tcEl.EnumerateArray())
                            {
                                var toolName = tc.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                                tc.TryGetProperty("args", out var argsEl);

                                if (toolName == "update_focus")
                                {
                                    var focus = GetArgString(argsEl, "focus");
                                    if (!string.IsNullOrWhiteSpace(focus)) latestFocus = focus;
                                    continue;
                                }

                                if (toolName == "update_steps")
                                {
                                    var parsedSteps = ParseChecklistFromArgs(argsEl);
                                    if (parsedSteps.Count > 0) checklist = parsedSteps;
                                    continue;
                                }

                                var (actionTag, desc, isCmd) = ParseAntigravityToolCall(
                                    toolName, argsEl, changedFiles, recentFiles, ref projectName);

                                if (!string.IsNullOrWhiteSpace(actionTag)) currentActionLabel = actionTag;
                                if (!string.IsNullOrWhiteSpace(desc))
                                {
                                    turnActions.Add(desc);
                                    if (isCmd) turnHasCommand = true;
                                    else turnHasFileOp = true;
                                }
                            }

                            if (turnActions.Count > 0)
                            {
                                var combined = string.Join(" · ", turnActions.Take(3));
                                if (turnActions.Count > 3) combined += $" 等{turnActions.Count}项";
                                timeline.Add(new AiActivityStep
                                {
                                    Icon = (turnHasCommand && !turnHasFileOp) ? "⚡" : "🛠",
                                    Description = combined,
                                    TimeLabel = timeLabel
                                });
                            }
                        }
                        continue;
                    }

                    // --- Claude Code / Codex 通用 JSONL 格式兼容 ---
                    ParseGenericAiJsonlLine(
                        root, timeLabel,
                        ref modelName, ref tokenCacheLabel, ref latestThinking,
                        ref firstUserPrompt, ref latestUserPrompt, ref currentActionLabel,
                        ref projectName, changedFiles, recentFiles, timeline);
                }
                catch
                {
                    // skip malformed line
                }
            }
        }
        catch
        {
            // ignore IO error
        }

        timeline.Reverse();
        var recentSteps = timeline.Take(16).ToList();
        if (recentSteps.Count == 0)
        {
            recentSteps.Add(new AiActivityStep
            {
                Icon = "✦",
                Description = "会话已就绪，等待下一步操作",
                TimeLabel = fi.LastWriteTime.ToString("HH:mm")
            });
        }

        var distinctChanged = changedFiles.Distinct(StringComparer.OrdinalIgnoreCase).Take(18).ToList();
        var distinctRecent = recentFiles.Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToList();

        var resolvedTitle = !string.IsNullOrWhiteSpace(latestFocus)
            ? latestFocus
            : (!string.IsNullOrWhiteSpace(latestUserPrompt) ? latestUserPrompt : firstUserPrompt);

        var pillSource = !string.IsNullOrWhiteSpace(firstUserPrompt) ? firstUserPrompt : resolvedTitle;
        var shortPill = Truncate(pillSource, 13);

        var result = new ParsedTranscript(
            fi.LastWriteTimeUtc,
            fi.Length,
            projectName,
            modelName,
            resolvedTitle,
            shortPill,
            tokenCacheLabel,
            string.IsNullOrWhiteSpace(currentActionLabel) ? "进行中" : currentActionLabel,
            latestThinking,
            sessionStartUtc,
            distinctChanged,
            distinctRecent,
            checklist,
            recentSteps);

        if (TranscriptCache.Count > 40) TranscriptCache.Clear();
        TranscriptCache[fi.FullName] = result;
        return result;
    }

    private static (string ActionTag, string Description, bool IsCommand) ParseAntigravityToolCall(
        string toolName,
        JsonElement argsEl,
        List<string> changedFiles,
        List<string> recentFiles,
        ref string projectName)
    {
        if (toolName is "write_file" or "edit_file")
        {
            var path = GetArgString(argsEl, "Path");
            var fn = ExtractFileName(path);
            UpdateProjectNameFromPath(path, ref projectName);
            if (!string.IsNullOrEmpty(fn)) changedFiles.Add(fn);
            var verb = toolName == "write_file" ? "创建文件" : "编辑文件";
            return (verb, string.IsNullOrEmpty(fn) ? verb : $"{verb}: {fn}", false);
        }

        if (toolName == "read_file")
        {
            var path = GetArgString(argsEl, "Path");
            var fn = ExtractFileName(path);
            UpdateProjectNameFromPath(path, ref projectName);
            if (!string.IsNullOrEmpty(fn) && !fn.Equals("transcript.jsonl", StringComparison.OrdinalIgnoreCase))
                recentFiles.Add(fn);
            return ("读取文件", string.IsNullOrEmpty(fn) ? "读取文件" : $"读取文件: {fn}", false);
        }

        if (toolName == "run_command")
        {
            var summary = GetArgString(argsEl, "toolSummary");
            if (string.IsNullOrWhiteSpace(summary))
                summary = Truncate(GetArgString(argsEl, "CommandLine"), 36);
            return ("运行命令", string.IsNullOrWhiteSpace(summary) ? "运行命令" : $"运行命令: {summary}", true);
        }

        if (toolName == "search_web")
        {
            var q = Truncate(GetArgString(argsEl, "query"), 30);
            return ("联网检索", string.IsNullOrWhiteSpace(q) ? "联网检索" : $"联网检索: {q}", false);
        }

        if (toolName is "grep_search" or "find_by_name")
        {
            var q = Truncate(GetArgString(argsEl, "Query") is { Length: > 0 } q1 ? q1 : GetArgString(argsEl, "Pattern"), 28);
            return ("检索代码", string.IsNullOrWhiteSpace(q) ? "检索代码" : $"检索代码: {q}", false);
        }

        if (toolName == "invoke_subagent")
        {
            var role = GetArgString(argsEl, "Role");
            return ("子代理", string.IsNullOrWhiteSpace(role) ? "调用子代理" : $"子代理: {role}", false);
        }

        return (toolName, $"执行: {toolName}", false);
    }

    private static void ParseGenericAiJsonlLine(
        JsonElement root,
        string timeLabel,
        ref string modelName,
        ref string tokenCacheLabel,
        ref string latestThinking,
        ref string firstUserPrompt,
        ref string latestUserPrompt,
        ref string currentActionLabel,
        ref string projectName,
        List<string> changedFiles,
        List<string> recentFiles,
        List<AiActivityStep> timeline)
    {
        if (root.TryGetProperty("cwd", out var cwdEl) && cwdEl.ValueKind == JsonValueKind.String)
        {
            var cwd = cwdEl.GetString() ?? "";
            if (!string.IsNullOrWhiteSpace(cwd))
                projectName = Path.GetFileName(cwd.TrimEnd('\\', '/'));
        }

        if (root.TryGetProperty("message", out var msgEl) && msgEl.ValueKind == JsonValueKind.Object)
        {
            if (msgEl.TryGetProperty("model", out var mEl) && mEl.ValueKind == JsonValueKind.String)
            {
                var fmt = FormatModelName(mEl.GetString() ?? "");
                if (!string.IsNullOrWhiteSpace(fmt)) modelName = fmt;
            }

            if (msgEl.TryGetProperty("usage", out var uEl) && uEl.ValueKind == JsonValueKind.Object)
            {
                long inTok = TryGetInt64(uEl, "input_tokens");
                long cacheTok = TryGetInt64(uEl, "cache_read_input_tokens");
                if (inTok > 0 || cacheTok > 0) tokenCacheLabel = FormatTokenCache(inTok, cacheTok);
            }

            var role = msgEl.TryGetProperty("role", out var rEl) ? rEl.GetString() : null;
            if (msgEl.TryGetProperty("content", out var contentEl))
            {
                if (contentEl.ValueKind == JsonValueKind.String && role == "user")
                {
                    var text = contentEl.GetString()?.Replace("\r", " ").Replace("\n", " ").Trim() ?? "";
                    if (text.Length > 2 && !text.StartsWith('<'))
                    {
                        if (string.IsNullOrEmpty(firstUserPrompt)) firstUserPrompt = text;
                        latestUserPrompt = text;
                    }
                }
                else if (contentEl.ValueKind == JsonValueKind.Array)
                {
                    var turnActions = new List<string>();
                    foreach (var block in contentEl.EnumerateArray())
                    {
                        var bType = block.TryGetProperty("type", out var btEl) ? btEl.GetString() : null;
                        if (bType == "thinking" && block.TryGetProperty("thinking", out var thEl))
                        {
                            var th = thEl.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(th)) latestThinking = th;
                        }
                        else if (bType == "tool_use")
                        {
                            var tName = block.TryGetProperty("name", out var tnEl) ? (tnEl.GetString() ?? "") : "";
                            block.TryGetProperty("input", out var inpEl);
                            var path = GetArgString(inpEl, "file_path");
                            if (string.IsNullOrEmpty(path)) path = GetArgString(inpEl, "path");
                            var fn = ExtractFileName(path);
                            if (tName is "Edit" or "Write" or "MultiEdit" && !string.IsNullOrEmpty(fn))
                            {
                                changedFiles.Add(fn);
                                currentActionLabel = "编辑文件";
                                turnActions.Add($"编辑文件: {fn}");
                            }
                            else if (tName is "Bash" or "shell")
                            {
                                var cmd = Truncate(GetArgString(inpEl, "command"), 32);
                                currentActionLabel = "运行命令";
                                turnActions.Add(string.IsNullOrEmpty(cmd) ? "运行命令" : $"运行命令: {cmd}");
                            }
                            else if (tName == "Read" && !string.IsNullOrEmpty(fn))
                            {
                                recentFiles.Add(fn);
                                currentActionLabel = "读取文件";
                                turnActions.Add($"读取文件: {fn}");
                            }
                            else if (!string.IsNullOrEmpty(tName))
                            {
                                currentActionLabel = tName;
                                turnActions.Add($"执行: {tName}");
                            }
                        }
                    }

                    if (turnActions.Count > 0)
                    {
                        timeline.Add(new AiActivityStep
                        {
                            Icon = "🛠",
                            Description = string.Join(" · ", turnActions.Take(3)),
                            TimeLabel = timeLabel
                        });
                    }
                }
            }
        }
    }

    private static List<AiChecklistStep> ParseChecklistFromArgs(JsonElement argsEl)
    {
        var list = new List<AiChecklistStep>();
        if (argsEl.ValueKind != JsonValueKind.Object) return list;
        if (!argsEl.TryGetProperty("steps", out var stepsEl)) return list;

        try
        {
            JsonElement arrEl = stepsEl;
            JsonDocument? nestedDoc = null;
            if (stepsEl.ValueKind == JsonValueKind.String)
            {
                var raw = stepsEl.GetString();
                if (string.IsNullOrWhiteSpace(raw)) return list;
                nestedDoc = JsonDocument.Parse(raw);
                arrEl = nestedDoc.RootElement;
            }

            using (nestedDoc)
            {
                if (arrEl.ValueKind != JsonValueKind.Array) return list;
                int idx = 1;
                foreach (var item in arrEl.EnumerateArray())
                {
                    var title = item.TryGetProperty("title", out var tEl) ? (tEl.GetString() ?? "") : "";
                    var status = item.TryGetProperty("status", out var sEl) ? (sEl.GetString() ?? "pending") : "pending";
                    if (!string.IsNullOrWhiteSpace(title))
                    {
                        list.Add(new AiChecklistStep { Index = idx++, Title = title, Status = status });
                    }
                }
            }
        }
        catch
        {
            // ignore
        }

        return list;
    }

    private static string GetArgString(JsonElement argsEl, string key)
    {
        if (argsEl.ValueKind != JsonValueKind.Object) return string.Empty;
        if (!argsEl.TryGetProperty(key, out var valEl) || valEl.ValueKind != JsonValueKind.String)
            return string.Empty;

        var raw = valEl.GetString() ?? string.Empty;
        if (raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"')
        {
            try { return JsonSerializer.Deserialize<string>(raw) ?? raw.Trim('"'); }
            catch { return raw.Trim('"'); }
        }
        return raw;
    }

    private static string ExtractUserRequestText(string content)
    {
        var match = UserRequestRegex().Match(content);
        var raw = match.Success ? match.Groups[1].Value : content;
        return raw.Replace("\r", " ").Replace("\n", " ").Trim();
    }

    private static string ExtractFileName(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try
        {
            var normalized = path.Replace('/', '\\').Trim();
            var fn = Path.GetFileName(normalized);
            return fn.Length is >= 1 and <= 48 ? fn : string.Empty;
        }
        catch { return string.Empty; }
    }

    private static void UpdateProjectNameFromPath(string path, ref string projectName)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (path.Contains(".gemini", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("AppData", StringComparison.OrdinalIgnoreCase)) return;

        try
        {
            var parts = path.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (parts[i].Equals("Desktop", StringComparison.OrdinalIgnoreCase) ||
                    parts[i].Equals("Projects", StringComparison.OrdinalIgnoreCase) ||
                    parts[i].Equals("Documents", StringComparison.OrdinalIgnoreCase) ||
                    parts[i].Equals("workspace", StringComparison.OrdinalIgnoreCase) ||
                    parts[i].Equals("repos", StringComparison.OrdinalIgnoreCase) ||
                    parts[i].Equals("code", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 < parts.Length - 1)
                    {
                        projectName = parts[i + 1];
                        return;
                    }
                }
            }
            if (string.IsNullOrEmpty(projectName) && parts.Length >= 2)
            {
                projectName = parts[^2];
            }
        }
        catch { }
    }

    public static string FormatModelName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var clean = raw.Trim();
        var parts = clean.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count > 1 && parts[^1].ToLowerInvariant() is "low" or "medium" or "high" or "xhigh" or "preview")
        {
            parts.RemoveAt(parts.Count - 1);
        }
        return string.Join(" ", parts.Select(p =>
            p.Length > 0 ? char.ToUpperInvariant(p[0]) + p[1..] : p));
    }

    public static string FormatTokenCache(long inputTokens, long cacheTokens)
    {
        long total = inputTokens + cacheTokens;
        if (total <= 0) return string.Empty;
        string tokStr = total >= 1000 ? $"{total / 1000.0:F1}k" : total.ToString();
        if (cacheTokens > 0)
        {
            int pct = (int)Math.Clamp(Math.Round(cacheTokens * 100.0 / total), 0, 100);
            return $"{tokStr} 缓存{pct}%";
        }
        return $"{tokStr} tok";
    }

    private static DateTime? TryReadTimestamp(JsonElement root)
    {
        if (root.TryGetProperty("created_at", out var cEl) && cEl.ValueKind == JsonValueKind.String
            && DateTime.TryParse(cEl.GetString(), out var dt1))
            return dt1.ToUniversalTime();

        if (root.TryGetProperty("timestamp", out var tEl) && tEl.ValueKind == JsonValueKind.String
            && DateTime.TryParse(tEl.GetString(), out var dt2))
            return dt2.ToUniversalTime();

        return null;
    }

    private static long TryGetInt64(JsonElement el, string prop)
    {
        if (el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n))
            return n;
        return 0;
    }

    private static string Truncate(string s, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        var clean = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return clean.Length > maxLen ? clean[..maxLen] + "…" : clean;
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
        if (span.TotalHours >= 1)
            return $"{(int)span.TotalHours:D2}:{span.Minutes:D2}:{span.Seconds:D2}";
        return $"{(int)span.TotalMinutes:D2}:{span.Seconds:D2}";
    }
}
