using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Services;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action<AppSettings> _onApply;
    private readonly Action _onCheckUpdate;
    private bool _initializing = true;
    private string _currentPage = "appearance";

    private static readonly (string Key, string Label)[] ThemeOptions =
    [
        ("MacWhite", "macOS 冰川白（默认）"),
        ("MacStarlight", "macOS 星光暖白"),
        ("MacBlack", "macOS 深空黑"),
        ("MacGraphite", "macOS 深空石墨"),
        ("Midnight", "macOS 午夜钛金属")
    ];

    private static readonly (string Key, string Label, string ModCap, string MainCap)[] HotKeyOptions =
    [
        ("Alt+I", "Alt + I（默认）", "Alt", "I"),
        ("Alt+Space", "Alt + Space", "Alt", "Space"),
        ("Ctrl+Alt+I", "Ctrl + Alt + I", "Ctrl+Alt", "I"),
        ("Ctrl+Shift+I", "Ctrl + Shift + I", "Ctrl+Shift", "I"),
        ("None", "禁用快捷键", "已禁用", "")
    ];

    public SettingsWindow(AppSettings settings, Action<AppSettings> onApply, Action onCheckUpdate)
    {
        InitializeComponent();
        _settings = settings;
        _onApply = onApply;
        _onCheckUpdate = onCheckUpdate;

        var ver = UpdateService.GetCurrentVersionString();
        VersionBadgeText.Text = $"v{ver}";
        AboutVersionText.Text = $"Pillux v{ver} · 原生 C# WPF (.NET 8) Windows 桌面光影胶囊";

        PopulateCombos();
        LoadFromSettings();
        SwitchPage("appearance");
        _initializing = false;
    }

    private void PopulateCombos()
    {
        ThemeCombo.Items.Clear();
        foreach (var (_, label) in ThemeOptions)
        {
            ThemeCombo.Items.Add(label);
        }

        MonitorCombo.Items.Clear();
        var screens = Forms.Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            MonitorCombo.Items.Add($"屏幕 {i + 1} · {s.Bounds.Width}×{s.Bounds.Height}{(s.Primary ? " [主屏]" : "")}");
        }

        HotKeyCombo.Items.Clear();
        foreach (var (_, label, _, _) in HotKeyOptions)
        {
            HotKeyCombo.Items.Add(label);
        }
    }

    private void LoadFromSettings()
    {
        _initializing = true;

        var themeIdx = Array.FindIndex(ThemeOptions, x => x.Key == _settings.ThemePreset);
        ThemeCombo.SelectedIndex = themeIdx >= 0 ? themeIdx : 0;

        AutoDockCheck.IsChecked = _settings.AutoDockIdle;
        DockedWidthSlider.Value = _settings.DockedBarWidth;
        DockedHeightSlider.Value = _settings.DockedBarHeight;
        HoverDelaySlider.Value = _settings.HoverExpandDelayMs;
        LeaveDelaySlider.Value = _settings.LeaveCollapseDelayMs;
        UpdatePreviewAndLabels();

        if (MonitorCombo.Items.Count > 0)
        {
            MonitorCombo.SelectedIndex = Math.Clamp(_settings.MonitorIndex, 0, MonitorCombo.Items.Count - 1);
        }

        var hkIdx = Array.FindIndex(HotKeyOptions, x => x.Key == _settings.HotKeyPreset);
        HotKeyCombo.SelectedIndex = hkIdx >= 0 ? hkIdx : 0;
        EnableDirectHotKeysCheck.IsChecked = _settings.EnableDirectHotKeys;
        UpdateKeyCaps();

        AutoStartCheck.IsChecked = SettingsService.IsAutoStartEnabled();
        HideFullscreenCheck.IsChecked = _settings.HideOnFullscreen;
        ShowCopyToastCheck.IsChecked = _settings.ShowCopyToast;
        ShowSystemHudCheck.IsChecked = _settings.ShowSystemHud;
        ShowAudioDeviceCheck.IsChecked = _settings.ShowAudioDeviceToast;
        AutoCheckUpdatesCheck.IsChecked = _settings.AutoCheckUpdatesOnStartup;

        _initializing = false;
    }

    private void UpdatePreviewAndLabels()
    {
        var w = (int)Math.Round(DockedWidthSlider.Value);
        var h = (int)Math.Round(DockedHeightSlider.Value);
        DockedWidthValue.Text = $"{w} px";
        DockedHeightValue.Text = $"{h} px";
        HoverDelayValue.Text = $"{(int)Math.Round(HoverDelaySlider.Value)} ms";
        LeaveDelayValue.Text = $"{(int)Math.Round(LeaveDelaySlider.Value)} ms";

        PreviewDockedBar.Width = w;
        PreviewDockedBar.Height = h;
        var r = Math.Min(h, 8);
        PreviewDockedBar.CornerRadius = new CornerRadius(0, 0, r, r);

        var themeKey = ThemeCombo.SelectedIndex >= 0 && ThemeCombo.SelectedIndex < ThemeOptions.Length
            ? ThemeOptions[ThemeCombo.SelectedIndex].Key
            : _settings.ThemePreset;
        var palette = ThemeService.GetPalette(themeKey);
        PreviewDockedBar.Background = palette.BackgroundBrush;
        PreviewDockedBar.BorderBrush = palette.BorderBrush;
        PreviewAccentLine.Background = palette.AccentLineBrush;
    }

    private void UpdateKeyCaps()
    {
        var idx = Math.Clamp(HotKeyCombo.SelectedIndex, 0, HotKeyOptions.Length - 1);
        var (_, _, modCap, mainCap) = HotKeyOptions[idx];
        KeyCapModText.Text = modCap;
        if (string.IsNullOrEmpty(mainCap))
        {
            KeyCapPlusText.Visibility = Visibility.Collapsed;
            KeyCapMainBorder.Visibility = Visibility.Collapsed;
        }
        else
        {
            KeyCapPlusText.Visibility = Visibility.Visible;
            KeyCapMainBorder.Visibility = Visibility.Visible;
            KeyCapMainText.Text = mainCap;
        }
    }

    private void SwitchPage(string page)
    {
        _currentPage = page;
        PageAppearance.Visibility = page == "appearance" ? Visibility.Visible : Visibility.Collapsed;
        PageDisplay.Visibility = page == "display" ? Visibility.Visible : Visibility.Collapsed;
        PageAlerts.Visibility = page == "alerts" ? Visibility.Visible : Visibility.Collapsed;
        PageSystem.Visibility = page == "system" ? Visibility.Visible : Visibility.Collapsed;
        PageAbout.Visibility = page == "about" ? Visibility.Visible : Visibility.Collapsed;

        PageTitleText.Text = page switch
        {
            "display" => "屏幕与快捷键",
            "alerts" => "通知与 HUD",
            "system" => "剪贴板与系统",
            "about" => "关于与更新",
            _ => "外观与预览"
        };

        var palette = ThemeService.GetPalette(_settings.ThemePreset);
        var activeBg = ThemeService.MakeFrozen(palette.ActiveTabBg);
        var activeBorder = ThemeService.MakeFrozen(palette.CardBorder);
        var activeFg = ThemeService.MakeFrozen(palette.TextPrimary);
        var idleFg = ThemeService.MakeFrozen(palette.TextSecondary);

        void StyleNav(System.Windows.Controls.Button btn, string tag)
        {
            bool active = tag == page;
            btn.Background = active ? activeBg : Brushes.Transparent;
            btn.BorderBrush = active ? activeBorder : Brushes.Transparent;
            btn.Foreground = active ? activeFg : idleFg;
        }

        StyleNav(NavAppearanceBtn, "appearance");
        StyleNav(NavDisplayBtn, "display");
        StyleNav(NavAlertsBtn, "alerts");
        StyleNav(NavSystemBtn, "system");
        StyleNav(NavAboutBtn, "about");
    }

    private void NavBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag })
        {
            SwitchPage(tag);
        }
    }

    private void PushChanges()
    {
        if (_initializing) return;

        if (ThemeCombo.SelectedIndex >= 0 && ThemeCombo.SelectedIndex < ThemeOptions.Length)
        {
            _settings.ThemePreset = ThemeOptions[ThemeCombo.SelectedIndex].Key;
            UpdatePreviewAndLabels();
            SwitchPage(_currentPage);
        }
        _settings.AutoDockIdle = AutoDockCheck.IsChecked == true;
        _settings.DockedBarWidth = (int)Math.Round(DockedWidthSlider.Value);
        _settings.DockedBarHeight = (int)Math.Round(DockedHeightSlider.Value);
        _settings.HoverExpandDelayMs = (int)Math.Round(HoverDelaySlider.Value);
        _settings.LeaveCollapseDelayMs = (int)Math.Round(LeaveDelaySlider.Value);
        if (MonitorCombo.SelectedIndex >= 0) _settings.MonitorIndex = MonitorCombo.SelectedIndex;
        if (HotKeyCombo.SelectedIndex >= 0 && HotKeyCombo.SelectedIndex < HotKeyOptions.Length)
        {
            _settings.HotKeyPreset = HotKeyOptions[HotKeyCombo.SelectedIndex].Key;
            UpdateKeyCaps();
        }
        _settings.EnableDirectHotKeys = EnableDirectHotKeysCheck.IsChecked == true;
        _settings.HideOnFullscreen = HideFullscreenCheck.IsChecked == true;
        _settings.ShowCopyToast = ShowCopyToastCheck.IsChecked == true;
        _settings.ShowSystemHud = ShowSystemHudCheck.IsChecked == true;
        _settings.ShowAudioDeviceToast = ShowAudioDeviceCheck.IsChecked == true;
        _settings.AutoCheckUpdatesOnStartup = AutoCheckUpdatesCheck.IsChecked == true;

        SettingsService.Save(_settings);
        _onApply(_settings);
    }

    private void SettingControl_Changed(object sender, RoutedEventArgs e) => PushChanges();

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        UpdatePreviewAndLabels();
        PushChanges();
    }

    private void Combo_SelectionChanged(object sender, SelectionChangedEventArgs e) => PushChanges();

    private void AutoStartCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        SettingsService.SetAutoStart(AutoStartCheck.IsChecked == true);
        _onApply(_settings);
    }

    private void ResetBtn_Click(object sender, RoutedEventArgs e)
    {
        var defaults = new AppSettings();
        _settings.ThemePreset = defaults.ThemePreset;
        _settings.AutoDockIdle = defaults.AutoDockIdle;
        _settings.DockedBarWidth = defaults.DockedBarWidth;
        _settings.DockedBarHeight = defaults.DockedBarHeight;
        _settings.HoverExpandDelayMs = defaults.HoverExpandDelayMs;
        _settings.LeaveCollapseDelayMs = defaults.LeaveCollapseDelayMs;
        _settings.MonitorIndex = defaults.MonitorIndex;
        _settings.HideOnFullscreen = defaults.HideOnFullscreen;
        _settings.HotKeyPreset = defaults.HotKeyPreset;
        _settings.EnableDirectHotKeys = defaults.EnableDirectHotKeys;
        _settings.ShowCopyToast = defaults.ShowCopyToast;
        _settings.ShowSystemHud = defaults.ShowSystemHud;
        _settings.ShowAudioDeviceToast = defaults.ShowAudioDeviceToast;
        _settings.AutoCheckUpdatesOnStartup = defaults.AutoCheckUpdatesOnStartup;

        LoadFromSettings();
        SettingsService.Save(_settings);
        _onApply(_settings);
    }

    private void OpenDataFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(SettingsService.DataDirectory);
            Process.Start(new ProcessStartInfo(SettingsService.DataDirectory) { UseShellExecute = true });
        }
        catch
        {
            // ignore
        }
    }

    private void OpenRepoBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/sunshineBoy-code/windows-dynamic-island")
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // ignore
        }
    }

    private void CheckUpdateBtn_Click(object sender, RoutedEventArgs e) => _onCheckUpdate();

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
}
