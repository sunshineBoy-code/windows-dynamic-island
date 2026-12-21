using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DynamicIsland.Services;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action<AppSettings> _onApply;
    private readonly Action _onCheckUpdate;
    private bool _initializing = true;

    private static readonly (string Key, string Label)[] HotKeyOptions =
    [
        ("Alt+I", "Alt + I（默认）"),
        ("Alt+Space", "Alt + Space"),
        ("Ctrl+Alt+I", "Ctrl + Alt + I"),
        ("Ctrl+Shift+I", "Ctrl + Shift + I"),
        ("None", "禁用快捷键")
    ];

    public SettingsWindow(AppSettings settings, Action<AppSettings> onApply, Action onCheckUpdate)
    {
        InitializeComponent();
        _settings = settings;
        _onApply = onApply;
        _onCheckUpdate = onCheckUpdate;

        VersionSubtitle.Text = $"v{UpdateService.GetCurrentVersionString()} · 所有修改实时生效";
        PopulateCombos();
        LoadFromSettings();
        _initializing = false;
    }

    private void PopulateCombos()
    {
        MonitorCombo.Items.Clear();
        var screens = Forms.Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            MonitorCombo.Items.Add($"屏幕 {i + 1} ({s.Bounds.Width}×{s.Bounds.Height}){(s.Primary ? " [主屏]" : "")}");
        }

        HotKeyCombo.Items.Clear();
        foreach (var (_, label) in HotKeyOptions)
        {
            HotKeyCombo.Items.Add(label);
        }
    }

    private void LoadFromSettings()
    {
        _initializing = true;

        AutoDockCheck.IsChecked = _settings.AutoDockIdle;
        DockedWidthSlider.Value = _settings.DockedBarWidth;
        DockedHeightSlider.Value = _settings.DockedBarHeight;
        HoverDelaySlider.Value = _settings.HoverExpandDelayMs;
        LeaveDelaySlider.Value = _settings.LeaveCollapseDelayMs;
        UpdateSliderLabels();

        if (MonitorCombo.Items.Count > 0)
        {
            MonitorCombo.SelectedIndex = Math.Clamp(_settings.MonitorIndex, 0, MonitorCombo.Items.Count - 1);
        }

        var hkIdx = Array.FindIndex(HotKeyOptions, x => x.Key == _settings.HotKeyPreset);
        HotKeyCombo.SelectedIndex = hkIdx >= 0 ? hkIdx : 0;

        AutoStartCheck.IsChecked = SettingsService.IsAutoStartEnabled();
        HideFullscreenCheck.IsChecked = _settings.HideOnFullscreen;
        ShowCopyToastCheck.IsChecked = _settings.ShowCopyToast;
        ShowSystemHudCheck.IsChecked = _settings.ShowSystemHud;
        ShowAudioDeviceCheck.IsChecked = _settings.ShowAudioDeviceToast;

        _initializing = false;
    }

    private void UpdateSliderLabels()
    {
        DockedWidthValue.Text = $"{(int)DockedWidthSlider.Value} px";
        DockedHeightValue.Text = $"{(int)DockedHeightSlider.Value} px";
        HoverDelayValue.Text = $"{(int)HoverDelaySlider.Value} ms";
        LeaveDelayValue.Text = $"{(int)LeaveDelaySlider.Value} ms";
    }

    private void PushChanges()
    {
        if (_initializing) return;

        _settings.AutoDockIdle = AutoDockCheck.IsChecked == true;
        _settings.DockedBarWidth = (int)Math.Round(DockedWidthSlider.Value);
        _settings.DockedBarHeight = (int)Math.Round(DockedHeightSlider.Value);
        _settings.HoverExpandDelayMs = (int)Math.Round(HoverDelaySlider.Value);
        _settings.LeaveCollapseDelayMs = (int)Math.Round(LeaveDelaySlider.Value);
        if (MonitorCombo.SelectedIndex >= 0) _settings.MonitorIndex = MonitorCombo.SelectedIndex;
        if (HotKeyCombo.SelectedIndex >= 0 && HotKeyCombo.SelectedIndex < HotKeyOptions.Length)
        {
            _settings.HotKeyPreset = HotKeyOptions[HotKeyCombo.SelectedIndex].Key;
        }
        _settings.HideOnFullscreen = HideFullscreenCheck.IsChecked == true;
        _settings.ShowCopyToast = ShowCopyToastCheck.IsChecked == true;
        _settings.ShowSystemHud = ShowSystemHudCheck.IsChecked == true;
        _settings.ShowAudioDeviceToast = ShowAudioDeviceCheck.IsChecked == true;

        SettingsService.Save(_settings);
        _onApply(_settings);
    }

    private void SettingControl_Changed(object sender, RoutedEventArgs e) => PushChanges();

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        UpdateSliderLabels();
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
        _settings.AutoDockIdle = defaults.AutoDockIdle;
        _settings.DockedBarWidth = defaults.DockedBarWidth;
        _settings.DockedBarHeight = defaults.DockedBarHeight;
        _settings.HoverExpandDelayMs = defaults.HoverExpandDelayMs;
        _settings.LeaveCollapseDelayMs = defaults.LeaveCollapseDelayMs;
        _settings.MonitorIndex = defaults.MonitorIndex;
        _settings.HideOnFullscreen = defaults.HideOnFullscreen;
        _settings.HotKeyPreset = defaults.HotKeyPreset;
        _settings.ShowCopyToast = defaults.ShowCopyToast;
        _settings.ShowSystemHud = defaults.ShowSystemHud;
        _settings.ShowAudioDeviceToast = defaults.ShowAudioDeviceToast;

        LoadFromSettings();
        SettingsService.Save(_settings);
        _onApply(_settings);
    }

    private void CheckUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        _onCheckUpdate();
    }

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
