using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace DynamicIsland.Services;

public sealed class UpdateCheckResult
{
    public bool Success { get; init; }
    public bool HasUpdate { get; init; }
    public string CurrentVersion { get; init; } = "0.3.0";
    public string LatestVersion { get; init; } = string.Empty;
    public string ReleasePageUrl { get; init; } = string.Empty;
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
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WindowsDynamicIsland/0.3.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static string GetCurrentVersionString()
    {
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        if (ver == null) return "0.3.0";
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

            string? installerUrl = null;
            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                    var dl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() : null;
                    if (name.Contains("Setup", StringComparison.OrdinalIgnoreCase) &&
                        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        installerUrl = dl;
                        break;
                    }
                    if (installerUrl == null && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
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
}
