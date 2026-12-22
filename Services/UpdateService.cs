using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace DynamicIsland.Services;

public sealed class UpdateCheckResult
{
    public bool Success { get; init; }
    public bool HasUpdate { get; init; }
    public string CurrentVersion { get; init; } = "2.1.0";
    public string LatestVersion { get; init; } = string.Empty;
    public string ReleasePageUrl { get; init; } = string.Empty;
    public string? PortableDownloadUrl { get; init; }
    public string? InstallerDownloadUrl { get; init; }
    public string ReleaseNotes { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }
}

public static class UpdateService
{
    private const string LatestReleaseApi =
        "https://api.github.com/repos/sunshineBoy-code/windows-dynamic-island/releases/latest";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Pillux/2.1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static string GetCurrentVersionString()
    {
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        if (ver == null) return "2.1.0";
        return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
    }

    public static async Task<UpdateCheckResult> CheckForUpdateAsync()
    {
        var currentStr = GetCurrentVersionString();
        try
        {
            using var resp = await Http.GetAsync(LatestReleaseApi);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = currentStr,
                    ErrorMessage = $"GitHub API 返回 {(int)resp.StatusCode}"
                };
            }

            await using var stream = await resp.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);
            var root = doc.RootElement;

            var tagName = root.TryGetProperty("tag_name", out var tagEl)
                ? (tagEl.GetString() ?? string.Empty).TrimStart('v', 'V')
                : string.Empty;
            var htmlUrl = root.TryGetProperty("html_url", out var urlEl)
                ? (urlEl.GetString() ?? string.Empty)
                : "https://github.com/sunshineBoy-code/windows-dynamic-island/releases";
            var body = root.TryGetProperty("body", out var bodyEl)
                ? (bodyEl.GetString() ?? string.Empty)
                : string.Empty;

            string? portableUrl = null;
            string? installerUrl = null;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                    var dl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() : null;
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;

                    if (name.Contains("Portable", StringComparison.OrdinalIgnoreCase))
                    {
                        portableUrl = dl;
                    }
                    else if (name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                    {
                        installerUrl = dl;
                    }
                }
            }

            var hasUpdate = Version.TryParse(tagName, out var latestVer)
                            && Version.TryParse(currentStr, out var curVer)
                            && latestVer > curVer;

            return new UpdateCheckResult
            {
                Success = true,
                HasUpdate = hasUpdate,
                CurrentVersion = currentStr,
                LatestVersion = string.IsNullOrEmpty(tagName) ? currentStr : tagName,
                ReleasePageUrl = htmlUrl,
                PortableDownloadUrl = portableUrl,
                InstallerDownloadUrl = installerUrl,
                ReleaseNotes = body
            };
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult
            {
                Success = false,
                CurrentVersion = currentStr,
                ErrorMessage = ex.Message
            };
        }
    }

    public static async Task<string?> DownloadFileAsync(
        string downloadUrl,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var resp = await Http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!resp.IsSuccessStatusCode) return null;

            var totalBytes = resp.Content.Headers.ContentLength ?? -1L;
            var fileName = Path.GetFileName(new Uri(downloadUrl).LocalPath);
            if (string.IsNullOrWhiteSpace(fileName) || !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                fileName = "Pillux-update.exe";
            }

            var targetPath = Path.Combine(Path.GetTempPath(), $"pillux_dl_{Guid.NewGuid():N}_{fileName}");
            await using var netStream = await resp.Content.ReadAsStreamAsync(cancellationToken);
            await using var fs = File.Open(targetPath, FileMode.Create, FileAccess.Write, FileShare.None);

            var buffer = new byte[65536];
            long received = 0;
            int lastReported = -1;
            int bytesRead;

            while ((bytesRead = await netStream.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await fs.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                received += bytesRead;

                if (totalBytes > 0)
                {
                    int pct = (int)Math.Clamp(received * 100L / totalBytes, 0, 100);
                    if (pct != lastReported)
                    {
                        lastReported = pct;
                        progress?.Report(pct);
                    }
                }
            }

            progress?.Report(100);
            return targetPath;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 丝滑静默热替换：退出当前进程 -> 自动覆盖当前 exe -> 瞬间拉起新版，无需手动停止或走安装向导。
    /// </summary>
    public static bool LaunchSeamlessSelfReplace(string downloadedNewExePath)
    {
        var currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(downloadedNewExePath))
            return false;

        try
        {
            var pid = Environment.ProcessId;
            var scriptPath = Path.Combine(Path.GetTempPath(), $"pillux_hotupdate_{Guid.NewGuid():N}.ps1");

            // 纯 PowerShell 静默等待旧进程释放句柄、重试覆写 exe、立即启动新版并清理临时文件
            var script = $@"
$ErrorActionPreference = 'SilentlyContinue'
for ($i = 0; $i -lt 40; $i++) {{
    if (-not (Get-Process -Id {pid} -ErrorAction SilentlyContinue)) {{ break }}
    Start-Sleep -Milliseconds 150
}}
for ($r = 0; $r -lt 15; $r++) {{
    try {{
        Copy-Item -LiteralPath '{downloadedNewExePath.Replace("'", "''")}' -Destination '{currentExe.Replace("'", "''")}' -Force -ErrorAction Stop
        break
    }} catch {{
        Start-Sleep -Milliseconds 200
    }}
}}
Start-Process -FilePath '{currentExe.Replace("'", "''")}'
Remove-Item -LiteralPath '{downloadedNewExePath.Replace("'", "''")}' -Force
Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force
";
            File.WriteAllText(scriptPath, script, System.Text.Encoding.UTF8);

            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
