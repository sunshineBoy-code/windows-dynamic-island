using System.Windows;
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
        "Aurora" => new IslandThemePalette(
            "Aurora",
            "极光翡翠",
            MakeBg(Color.FromArgb(240, 14, 42, 48), Color.FromArgb(244, 15, 32, 54), Color.FromArgb(246, 12, 24, 38)),
            MakeBorder(Color.FromArgb(215, 52, 211, 153), Color.FromArgb(145, 56, 189, 248), Color.FromArgb(215, 45, 212, 191)),
            MakeLine(Color.FromRgb(52, 211, 153), Color.FromRgb(56, 189, 248)),
            Color.FromRgb(10, 46, 48)),

        "Sunset" => new IslandThemePalette(
            "Sunset",
            "暮霞玫瑰",
            MakeBg(Color.FromArgb(240, 56, 24, 48), Color.FromArgb(244, 42, 22, 52), Color.FromArgb(246, 30, 18, 40)),
            MakeBorder(Color.FromArgb(215, 251, 146, 60), Color.FromArgb(150, 244, 114, 182), Color.FromArgb(215, 192, 132, 252)),
            MakeLine(Color.FromRgb(251, 146, 60), Color.FromRgb(244, 114, 182)),
            Color.FromRgb(58, 18, 42)),

        "Ocean" => new IslandThemePalette(
            "Ocean",
            "深海蔚蓝",
            MakeBg(Color.FromArgb(240, 18, 40, 74), Color.FromArgb(244, 16, 32, 62), Color.FromArgb(246, 13, 25, 48)),
            MakeBorder(Color.FromArgb(220, 56, 189, 248), Color.FromArgb(150, 96, 165, 250), Color.FromArgb(220, 129, 140, 248)),
            MakeLine(Color.FromRgb(56, 189, 248), Color.FromRgb(96, 165, 250)),
            Color.FromRgb(12, 36, 72)),

        // 默认：星云蓝紫（告别黑乎乎，高级通透蓝紫玻璃质感）
        _ => new IslandThemePalette(
            "Nebula",
            "星云蓝紫（默认）",
            MakeBg(Color.FromArgb(240, 30, 41, 74), Color.FromArgb(244, 34, 30, 68), Color.FromArgb(246, 24, 24, 52)),
            MakeBorder(Color.FromArgb(220, 56, 189, 248), Color.FromArgb(160, 129, 140, 248), Color.FromArgb(220, 192, 132, 252)),
            MakeLine(Color.FromRgb(56, 189, 248), Color.FromRgb(192, 132, 252)),
            Color.FromRgb(28, 24, 68))
    };

    private static LinearGradientBrush MakeBg(Color top, Color mid, Color bottom)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        b.GradientStops.Add(new GradientStop(top, 0.0));
        b.GradientStops.Add(new GradientStop(mid, 0.55));
        b.GradientStops.Add(new GradientStop(bottom, 1.0));
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush MakeBorder(Color c1, Color c2, Color c3)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        b.GradientStops.Add(new GradientStop(c1, 0.0));
        b.GradientStops.Add(new GradientStop(c2, 0.5));
        b.GradientStops.Add(new GradientStop(c3, 1.0));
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
