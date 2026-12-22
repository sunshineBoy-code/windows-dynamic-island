using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace DynamicIsland.Services;

public sealed record IslandThemePalette(
    string Key,
    string DisplayName,
    bool IsLight,
    LinearGradientBrush BackgroundBrush,
    LinearGradientBrush BorderBrush,
    LinearGradientBrush AccentLineBrush,
    Color ShadowColor,
    double ShadowOpacity,
    Color CardBg,
    Color CardBorder,
    Color ControlBg,
    Color ActiveTabBg,
    Color TextPrimary,
    Color TextSecondary,
    Color TextMuted,
    Color AccentColor,
    Color PlayBtnBg,
    Color PlayBtnFg);

public static class ThemeService
{
    public static IslandThemePalette GetPalette(string? presetKey) => presetKey switch
    {
        // macOS 星光暖白（Apple Starlight 柔和奶白磨砂）
        "MacStarlight" => new IslandThemePalette(
            "MacStarlight",
            "macOS 星光暖白",
            IsLight: true,
            MakeVerticalBg(Color.FromArgb(244, 252, 249, 244), Color.FromArgb(240, 242, 237, 229)),
            MakeVerticalBg(Color.FromArgb(255, 255, 255, 255), Color.FromArgb(140, 200, 190, 178)),
            MakeLine(Color.FromRgb(0, 122, 255), Color.FromRgb(90, 200, 250)),
            Color.FromRgb(45, 38, 30),
            ShadowOpacity: 0.22,
            CardBg: Color.FromArgb(185, 255, 255, 255),
            CardBorder: Color.FromArgb(28, 80, 68, 52),
            ControlBg: Color.FromArgb(20, 60, 50, 40),
            ActiveTabBg: Color.FromArgb(255, 255, 255, 255),
            TextPrimary: Color.FromRgb(29, 29, 31),
            TextSecondary: Color.FromRgb(88, 84, 78),
            TextMuted: Color.FromRgb(138, 132, 124),
            AccentColor: Color.FromRgb(0, 122, 255),
            PlayBtnBg: Color.FromRgb(29, 29, 31),
            PlayBtnFg: Color.FromRgb(255, 255, 255)),

        // macOS 深空纯黑（NotchIsland 同款深邃纯黑 + 柔和深灰卡片）
        "MacBlack" => new IslandThemePalette(
            "MacBlack",
            "macOS 深空黑",
            IsLight: false,
            MakeVerticalBg(Color.FromArgb(248, 10, 11, 14), Color.FromArgb(250, 5, 6, 8)),
            MakeVerticalBg(Color.FromArgb(65, 255, 255, 255), Color.FromArgb(22, 255, 255, 255)),
            MakeLine(Color.FromRgb(10, 132, 255), Color.FromRgb(52, 211, 153)),
            Color.FromRgb(0, 0, 0),
            ShadowOpacity: 0.65,
            CardBg: Color.FromArgb(255, 20, 21, 26),
            CardBorder: Color.FromArgb(28, 255, 255, 255),
            ControlBg: Color.FromArgb(255, 28, 30, 36),
            ActiveTabBg: Color.FromArgb(46, 255, 255, 255),
            TextPrimary: Color.FromRgb(245, 245, 247),
            TextSecondary: Color.FromArgb(185, 255, 255, 255),
            TextMuted: Color.FromArgb(115, 255, 255, 255),
            AccentColor: Color.FromRgb(10, 132, 255),
            PlayBtnBg: Color.FromRgb(255, 255, 255),
            PlayBtnFg: Color.FromRgb(10, 11, 14)),

        // macOS 深空石墨（Apple Dark Glass）
        "MacGraphite" => new IslandThemePalette(
            "MacGraphite",
            "macOS 深空石墨",
            IsLight: false,
            MakeVerticalBg(Color.FromArgb(228, 42, 43, 48), Color.FromArgb(238, 28, 29, 34)),
            MakeVerticalBg(Color.FromArgb(98, 255, 255, 255), Color.FromArgb(26, 255, 255, 255)),
            MakeLine(Color.FromRgb(10, 132, 255), Color.FromRgb(90, 200, 250)),
            Color.FromRgb(0, 0, 0),
            ShadowOpacity: 0.55,
            CardBg: Color.FromArgb(16, 255, 255, 255),
            CardBorder: Color.FromArgb(24, 255, 255, 255),
            ControlBg: Color.FromArgb(24, 255, 255, 255),
            ActiveTabBg: Color.FromArgb(44, 255, 255, 255),
            TextPrimary: Color.FromRgb(245, 245, 247),
            TextSecondary: Color.FromArgb(185, 255, 255, 255),
            TextMuted: Color.FromArgb(115, 255, 255, 255),
            AccentColor: Color.FromRgb(10, 132, 255),
            PlayBtnBg: Color.FromRgb(255, 255, 255),
            PlayBtnFg: Color.FromRgb(17, 24, 39)),

        // macOS 午夜钛金属（Apple Midnight）
        "Midnight" => new IslandThemePalette(
            "Midnight",
            "macOS 午夜钛金属",
            IsLight: false,
            MakeVerticalBg(Color.FromArgb(230, 30, 38, 50), Color.FromArgb(240, 21, 27, 37)),
            MakeVerticalBg(Color.FromArgb(92, 226, 232, 240), Color.FromArgb(30, 148, 163, 184)),
            MakeLine(Color.FromRgb(10, 132, 255), Color.FromRgb(100, 210, 255)),
            Color.FromRgb(10, 16, 28),
            ShadowOpacity: 0.58,
            CardBg: Color.FromArgb(16, 255, 255, 255),
            CardBorder: Color.FromArgb(24, 255, 255, 255),
            ControlBg: Color.FromArgb(24, 255, 255, 255),
            ActiveTabBg: Color.FromArgb(44, 255, 255, 255),
            TextPrimary: Color.FromRgb(245, 247, 250),
            TextSecondary: Color.FromArgb(185, 255, 255, 255),
            TextMuted: Color.FromArgb(115, 255, 255, 255),
            AccentColor: Color.FromRgb(10, 132, 255),
            PlayBtnBg: Color.FromRgb(255, 255, 255),
            PlayBtnFg: Color.FromRgb(17, 24, 39)),

        // 默认：macOS 冰川白（Apple 标志性浅色毛玻璃，清透轻盈不压抑）
        _ => new IslandThemePalette(
            "MacWhite",
            "macOS 冰川白（默认）",
            IsLight: true,
            MakeVerticalBg(Color.FromArgb(244, 248, 249, 252), Color.FromArgb(238, 235, 239, 245)),
            MakeVerticalBg(Color.FromArgb(255, 255, 255, 255), Color.FromArgb(160, 196, 204, 218)),
            MakeLine(Color.FromRgb(0, 122, 255), Color.FromRgb(90, 200, 250)),
            Color.FromRgb(28, 36, 52),
            ShadowOpacity: 0.22,
            CardBg: Color.FromArgb(190, 255, 255, 255),
            CardBorder: Color.FromArgb(26, 0, 0, 0),
            ControlBg: Color.FromArgb(16, 0, 0, 0),
            ActiveTabBg: Color.FromArgb(255, 255, 255, 255),
            TextPrimary: Color.FromRgb(29, 29, 31),
            TextSecondary: Color.FromRgb(81, 81, 84),
            TextMuted: Color.FromRgb(134, 134, 139),
            AccentColor: Color.FromRgb(0, 122, 255),
            PlayBtnBg: Color.FromRgb(29, 29, 31),
            PlayBtnFg: Color.FromRgb(255, 255, 255))
    };

    /// <summary>
    /// 将所选主题写入全局 Application.Resources，所有窗口的 DynamicResource 瞬间同步换肤。
    /// </summary>
    public static IslandThemePalette ApplyGlobalResources(string? presetKey)
    {
        var p = GetPalette(presetKey);
        var res = System.Windows.Application.Current?.Resources;
        if (res != null)
        {
            res["ThemeSurfaceBrush"] = p.BackgroundBrush;
            res["ThemeBorderBrush"] = p.BorderBrush;
            res["ThemeAccentLineBrush"] = p.AccentLineBrush;
            res["ThemeCardBgBrush"] = MakeFrozen(p.CardBg);
            res["ThemeCardBorderBrush"] = MakeFrozen(p.CardBorder);
            res["ThemeControlBgBrush"] = MakeFrozen(p.ControlBg);
            res["ThemeActiveTabBrush"] = MakeFrozen(p.ActiveTabBg);
            res["ThemeTextPrimaryBrush"] = MakeFrozen(p.TextPrimary);
            res["ThemeTextSecondaryBrush"] = MakeFrozen(p.TextSecondary);
            res["ThemeTextMutedBrush"] = MakeFrozen(p.TextMuted);
            res["ThemeAccentBrush"] = MakeFrozen(p.AccentColor);
            res["ThemePlayBtnBgBrush"] = MakeFrozen(p.PlayBtnBg);
            res["ThemePlayBtnFgBrush"] = MakeFrozen(p.PlayBtnFg);
            res["ThemeTrackBgBrush"] = MakeFrozen(p.IsLight ? Color.FromArgb(30, 0, 0, 0) : Color.FromArgb(38, 255, 255, 255));
            res["ThemeHoverBgBrush"] = MakeFrozen(p.IsLight ? Color.FromArgb(20, 0, 0, 0) : Color.FromArgb(32, 255, 255, 255));
            res["ThemeSidebarBgBrush"] = MakeFrozen(p.IsLight ? Color.FromArgb(130, 240, 242, 247) : Color.FromArgb(14, 255, 255, 255));
            res["ThemeBadgeTextBrush"] = MakeFrozen(p.IsLight ? Color.FromRgb(0, 102, 204) : Color.FromRgb(125, 211, 252));
            res["ThemeBadgeBgBrush"] = MakeFrozen(p.IsLight ? Color.FromArgb(26, 0, 122, 255) : Color.FromArgb(38, 56, 189, 248));
            res["ThemeGreenTextBrush"] = MakeFrozen(p.IsLight ? Color.FromRgb(22, 130, 74) : Color.FromRgb(110, 231, 183));
            res["ThemeGreenBgBrush"] = MakeFrozen(p.IsLight ? Color.FromArgb(28, 22, 163, 74) : Color.FromArgb(38, 52, 211, 153));
        }
        return p;
    }

    public static SolidColorBrush MakeFrozen(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush MakeVerticalBg(Color top, Color bottom)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
        b.GradientStops.Add(new GradientStop(top, 0.0));
        b.GradientStops.Add(new GradientStop(bottom, 1.0));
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
