using System.IO;
using DynamicIsland.Services;

int passed = 0;
int failed = 0;

void RunTest(string name, Action body)
{
    try
    {
        body();
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"[FAIL] {name}: {ex.Message}");
    }
}

void AssertEqual<T>(T expected, T actual, string? msg = null)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"{msg ?? "AssertEqual"}: expected '{expected}', got '{actual}'");
}

void AssertTrue(bool cond, string msg)
{
    if (!cond) throw new Exception(msg);
}

// 1. SettingsService.Normalize & ParseHotKey
RunTest("SettingsService.Normalize clamps bounds and migrates legacy themes", () =>
{
    var s = new AppSettings
    {
        ThemePreset = "Sonoma",
        DockedBarWidth = 999,
        DockedBarHeight = 1,
        HoverExpandDelayMs = 10,
        LeaveCollapseDelayMs = 9999,
        HotKeyPreset = ""
    };
    SettingsService.Normalize(s);
    AssertEqual("MacWhite", s.ThemePreset);
    AssertEqual(240, s.DockedBarWidth);
    AssertEqual(4, s.DockedBarHeight);
    AssertEqual(50, s.HoverExpandDelayMs);
    AssertEqual(1200, s.LeaveCollapseDelayMs);
    AssertEqual("Alt+I", s.HotKeyPreset);
});

RunTest("AppSettings.ParseHotKey parses presets accurately", () =>
{
    var (_, _, noneEnabled) = AppSettings.ParseHotKey("None");
    AssertTrue(!noneEnabled, "None should disable hotkey");

    var (mods, vk, enabled) = AppSettings.ParseHotKey("Ctrl+Alt+I");
    AssertTrue(enabled, "Ctrl+Alt+I should be enabled");
    AssertEqual(0x0003u, mods);
    AssertEqual(0x49u, vk);
});

// 2. UpdateService version comparison & SHA256 parsing
RunTest("UpdateService.IsNewerVersion handles semver & prefixes", () =>
{
    AssertTrue(UpdateService.IsNewerVersion("3.2.0", "v3.3.0"), "3.3.0 > 3.2.0");
    AssertTrue(!UpdateService.IsNewerVersion("3.3.0", "v3.3.0"), "equal should be false");
    AssertTrue(!UpdateService.IsNewerVersion("3.3.0", "3.2.9"), "older should be false");
    AssertTrue(!UpdateService.IsNewerVersion("3.3.0", "not-a-version"), "invalid should be false");
});

RunTest("UpdateService.ParseExpectedSha256 extracts matching hash", () =>
{
    var hashA = new string('a', 64);
    var hashB = new string('b', 64);
    var sums = $"{hashA}  Pillux-Setup-v3.3.0.exe\n{hashB}  *Pillux-Portable-v3.3.0-win-x64.exe\n";
    AssertEqual(hashA, UpdateService.ParseExpectedSha256(sums, "Pillux-Setup-v3.3.0.exe"));
    AssertEqual(hashB, UpdateService.ParseExpectedSha256(sums, "Pillux-Portable-v3.3.0-win-x64.exe"));
    AssertEqual<string?>(null, UpdateService.ParseExpectedSha256(sums, "Missing.exe"));
});

// 3. AiMonitorService formatting helpers
RunTest("AiMonitorService.FormatModelName strips effort suffixes and capitalizes", () =>
{
    AssertEqual("Gemini 2.5 Pro", AiMonitorService.FormatModelName("gemini-2.5-pro-high"));
    AssertEqual("Claude Sonnet 4", AiMonitorService.FormatModelName("claude_sonnet_4_preview"));
    AssertEqual(string.Empty, AiMonitorService.FormatModelName("   "));
});

RunTest("AiMonitorService.FormatTokenCache formats totals and cache ratio", () =>
{
    AssertEqual("10.0k 缓存80%", AiMonitorService.FormatTokenCache(2000, 8000));
    AssertEqual("500 tok", AiMonitorService.FormatTokenCache(500, 0));
    AssertEqual(string.Empty, AiMonitorService.FormatTokenCache(0, 0));
});

// 4. MediaService timeline interpolation
RunTest("MediaService.ComputePositionFromAnchor interpolates playing and freezes paused", () =>
{
    var anchor = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    var playing = MediaService.ComputePositionFromAnchor(10.0, anchor, anchor.AddSeconds(5.5), isPlaying: true, durationSecs: 180.0);
    AssertEqual(15.5, playing);

    var clamped = MediaService.ComputePositionFromAnchor(178.0, anchor, anchor.AddSeconds(10), isPlaying: true, durationSecs: 180.0);
    AssertEqual(180.0, clamped);

    var paused = MediaService.ComputePositionFromAnchor(42.0, anchor, anchor.AddSeconds(30), isPlaying: false, durationSecs: 180.0);
    AssertEqual(42.0, paused);
});

// 5. AppLogger.AtomicWriteText
RunTest("AppLogger.AtomicWriteText overwrites atomically without leftover tmp files", () =>
{
    var tempDir = Path.Combine(Path.GetTempPath(), $"pillux_test_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tempDir);
    try
    {
        var target = Path.Combine(tempDir, "config.json");
        AppLogger.AtomicWriteText(target, "{\"v\":1}");
        AppLogger.AtomicWriteText(target, "{\"v\":2}");
        AssertEqual("{\"v\":2}", File.ReadAllText(target));
        var leftoverTmps = Directory.GetFiles(tempDir, "*.tmp");
        AssertEqual(0, leftoverTmps.Length, "No leftover .tmp files");
    }
    finally
    {
        try { Directory.Delete(tempDir, recursive: true); } catch { }
    }
});

// 6. SystemInsightsService native Win32 GetExtendedTcpTable
RunTest("SystemInsightsService.GetListeningTcpPorts succeeds via native iphlpapi", () =>
{
    var ports = SystemInsightsService.GetListeningTcpPorts(limit: 10);
    AssertTrue(ports != null, "Ports list should not be null");
});

Console.WriteLine($"\nSummary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
