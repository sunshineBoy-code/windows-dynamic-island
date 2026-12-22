using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace DynamicIsland.Services;

public sealed record IslandThemePalette(
    string Key,
    string DisplayName,
    LinearGradientBrush BackgroundBrush,
    LinearGradientBrush BorderBrush,
    LinearGradientBrush AccentLineBrush,
    Color ShadowColor);

public static class ThemeService
{
    public static IslandThemePalette GetPalette(string? presetKey) => presetKey switch
    {
        // macOS 午夜钛金属（MacBook Air 午夜色冷调深蓝灰磨砂 + 钛银玻璃边）
        "Midnight" => new IslandThemePalette(
            "Midnight",
            "macOS 午夜钛金属",
            MakeVerticalBg(Color.FromArgb(228, 30, 38, 50), Color.FromArgb(236, 21, 27, 37)),
            MakeGlassBorder(Color.FromArgb(92, 226, 232, 240), Color.FromArgb(30, 148, 163, 184)),
            MakeLine(Color.FromRgb(10, 132, 255), Color.FromRgb(100, 210, 255)),
            Color.FromRgb(10, 16, 28)),

        // macOS 沙漠钛金（暖调高级哑光钛灰磨砂 + 暖银香槟细边）
        "Titanium" => new IslandThemePalette(
            "Titanium",
            "macOS 沙漠钛金",
            MakeVerticalBg(Color.FromArgb(228, 44, 40, 36), Color.FromArgb(236, 31, 28, 25)),
            MakeGlassBorder(Color.FromArgb(92, 236, 224, 208), Color.FromArgb(28, 180, 164, 142)),
            MakeLine(Color.FromRgb(214, 186, 152), Color.FromRgb(245, 224, 195)),
            Color.FromRgb(22, 18, 14)),

        // macOS Sonoma 柔和蓝青磨砂（清透森林蓝灰玻璃）
        "Sonoma" => new IslandThemePalette(
            "Sonoma",
            "macOS Sonoma 雾蓝",
            MakeVerticalBg(Color.FromArgb(226, 28, 44, 52), Color.FromArgb(235, 20, 32, 40)),
            MakeGlassBorder(Color.FromArgb(90, 207, 250, 254), Color.FromArgb(30, 103, 232, 249)),
            MakeLine(Color.FromRgb(90, 200, 250), Color.FromRgb(100, 210, 255)),
            Color.FromRgb(10, 24, 30)),

        // 默认：macOS 深空石墨磨砂（Control Center 同款半透明炭灰玻璃 + 1px 银白顶部高光边）
        _ => new IslandThemePalette(
            "MacGraphite",
            "macOS 深空石墨（默认）",
            MakeVerticalBg(Color.FromArgb(224, 42, 43, 48), Color.FromArgb(234, 28, 29, 34)),
            MakeGlassBorder(Color.FromArgb(98, 255, 255, 255), Color.FromArgb(26, 255, 255, 255)),
            MakeLine(Color.FromRgb(10, 132, 255), Color.FromRgb(90, 200, 250)),
            Color.FromRgb(0, 0, 0))
    };

    private static LinearGradientBrush MakeVerticalBg(Color top, Color bottom)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
        b.GradientStops.Add(new GradientStop(top, 0.0));
        b.GradientStops.Add(new GradientStop(bottom, 1.0));
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush MakeGlassBorder(Color topHighlight, Color bottomSoft)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
        b.GradientStops.Add(new GradientStop(topHighlight, 0.0));
        b.GradientStops.Add(new GradientStop(bottomSoft, 1.0));
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush MakeLine(Color c1, Color c2)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
        b.GradientStops.Add(new GradientStop(c1, 0.0));
        b.GradientStops.Add(new GradientStop(c2, 1.0));
        b.Freeze();
        return b;
    }
}
