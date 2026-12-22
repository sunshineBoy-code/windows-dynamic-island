using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DynamicIsland.Models;
using DynamicIsland.Services;
using Microsoft.Win32;
using Brushes = System.Windows.Media.Brushes;
using Clipboard = System.Windows.Clipboard;
using Color = System.Windows.Media.Color;
using Forms = System.Windows.Forms;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Point = System.Windows.Point;

namespace DynamicIsland;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private static readonly SolidColorBrush FrozenMuteLineBrush = CreateFrozenBrush(Color.FromRgb(244, 63, 94));
    private static readonly SolidColorBrush FrozenMicMutedLightBg = CreateFrozenBrush(Color.FromArgb(32, 239, 68, 68));
    private static readonly SolidColorBrush FrozenMicMutedLightFg = CreateFrozenBrush(Color.FromRgb(220, 38, 38));
    private static readonly SolidColorBrush FrozenMicMutedDarkBg = CreateFrozenBrush(Color.FromArgb(65, 244, 63, 94));
    private static readonly SolidColorBrush FrozenMicMutedDarkFg = CreateFrozenBrush(Color.FromRgb(253, 164, 175));
    private static readonly SolidColorBrush FrozenPinActiveBg = CreateFrozenBrush(Color.FromArgb(45, 0, 122, 255));
    private static readonly SolidColorBrush FrozenPinActiveFg = CreateFrozenBrush(Color.FromRgb(0, 122, 255));
    private static readonly SolidColorBrush FrozenRingGreen = CreateFrozenBrush(Color.FromRgb(52, 199, 89));
    private static readonly SolidColorBrush FrozenRingOrange = CreateFrozenBrush(Color.FromRgb(255, 159, 10));
    private static readonly SolidColorBrush FrozenRingRed = CreateFrozenBrush(Color.FromRgb(255, 59, 48));
    private static readonly SolidColorBrush FrozenToastBlueFg = CreateFrozenBrush(Color.FromRgb(0, 122, 255));
    private static readonly SolidColorBrush FrozenToastBlueBg = CreateFrozenBrush(Color.FromArgb(32, 0, 122, 255));
    private static readonly SolidColorBrush FrozenToastGreenFg = CreateFrozenBrush(Color.FromRgb(22, 163, 74));
    private static readonly SolidColorBrush FrozenToastGreenBg = CreateFrozenBrush(Color.FromArgb(32, 22, 163, 74));
    private static readonly LinearGradientBrush FrozenHudBatteryBrush = CreateFrozenGradient(Color.FromRgb(52, 211, 153), Color.FromRgb(45, 212, 191));
    private static readonly LinearGradientBrush FrozenHudBrightnessBrush = CreateFrozenGradient(Color.FromRgb(251, 191, 36), Color.FromRgb(253, 224, 71));
    private static readonly LinearGradientBrush FrozenHudVolumeBrush = CreateFrozenGradient(Color.FromRgb(0, 122, 255), Color.FromRgb(90, 200, 250));
    private static readonly LinearGradientBrush FrozenAiActiveLineBrush = CreateFrozenGradient(Color.FromRgb(0, 122, 255), Color.FromRgb(52, 199, 89));

    private static SolidColorBrush CreateFrozenBrush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static LinearGradientBrush CreateFrozenGradient(Color c1, Color c2)
    {
        var b = new LinearGradientBrush(c1, c2, 0);
        b.Freeze();
        return b;
    }

    private readonly MediaService _mediaService = new();
    private readonly AudioVisualizerService _visualizer = new();
    private readonly DownloadsWatcherService _downloadsWatcher;
    private readonly float[] _eqLevelsBuffer = new float[4];

    private readonly ObservableCollection<ShelfItem> _shelfItems = [];
    private readonly List<ClipboardEntry> _allClipboardItems = [];
    private readonly ObservableCollection<ClipboardEntry> _filteredClipboardItems = [];
    private readonly ObservableCollection<QuickAppItem> _quickApps = [];
    private readonly ObservableCollection<ProcessMemoryItem> _memRanking = [];
    private readonly ObservableCollection<TcpPortItem> _tcpPorts = [];
    private readonly ObservableCollection<AiSessionInfo> _aiSessions = [];
    private readonly Queue<int> _cpuHistory = new();
    private bool _hasActiveAiSession;
    private bool _isAiGlowAnimating;

    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _eqTimer;
    private readonly DispatcherTimer _insightsTimer;
    private readonly DispatcherTimer _hoverExpandTimer;
    private readonly DispatcherTimer _leaveCollapseTimer;
    private readonly DispatcherTimer _hudHideTimer;
    private readonly DispatcherTimer _toastHideTimer;
    private readonly DispatcherTimer _noteSaveTimer;

    private AppSettings _settings = new();
    private SettingsWindow? _settingsWindow;
    private Forms.NotifyIcon? _trayIcon;
    private nint _hwnd;

    private string[] _noteDrafts = new string[NotesService.DraftCount];
    private int _activeDraftIndex;
    private bool _loadingDraft;

    private bool _isExpanded;
    private bool _isPinnedOpen;
    private bool _isManageAppsMode;
    private bool _isHudVisible;
    private bool _isToastVisible;
    private bool _toastHasDetail;
    private bool _isHiddenForFullscreen;
    private bool _updatingVolumeSlider;
    private bool _isDraggingOutFile;
    private bool _isDownloadingUpdate;
    private bool _micMuted;
    private Point _dragStartPoint;
    private string _activeTab = "apps";
    private string _sysSubTab = "mem";
    private string _clipFilter = "all";
    private ClipboardEntry? _selectedClipEntry;
    private AiSessionInfo? _selectedAiSession;
    private bool _isAiFullWidth;
    private bool _isAiThinkingExpanded;

    private double _animTargetWidth = -1;
    private double _animTargetHeight = -1;
    private double _animTargetTopMargin = -1;
    private DateTime _suppressHoverUntilUtc = DateTime.MinValue;
    private bool _pollInFlight;
    private int _pollTickCount;
    private double _lastTotalMemoryGb = 16.0;
    private Color? _lastAppliedAccent;
    private LinearGradientBrush? _cachedMediaAccentBrush;
    private SolidColorBrush? _cachedEq1Brush;
    private SolidColorBrush? _cachedEq2Brush;

    private MediaSnapshot _media = new();
    private int? _lastVolume;
    private bool? _lastMuted;
    private bool? _lastCharging;
    private int? _lastBrightness;
    private string? _lastAudioDeviceName;

    public Visibility ManageAppsVisibility => _isManageAppsMode ? Visibility.Visible : Visibility.Collapsed;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        _settings = SettingsService.Load();

        ShelfItemsControl.ItemsSource = _shelfItems;
        ClipItemsControl.ItemsSource = _filteredClipboardItems;
        QuickAppsControl.ItemsSource = _quickApps;
        MemRankingControl.ItemsSource = _memRanking;
        TcpPortsControl.ItemsSource = _tcpPorts;
        AiSessionsControl.ItemsSource = _aiSessions;

        _noteSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _noteSaveTimer.Tick += (_, _) => FlushNotesIfDirty();

        LoadQuickApps();
        LoadPersistedClipboard();
        LoadPersistedShelf();
        LoadNotes();
        ApplyThemePalette();
        UpdateClipFilterHighlight();
        UpdateSysSubTabHighlight();
        UpdateTabHighlight();

        _downloadsWatcher = new DownloadsWatcherService(OnBrowserDownloadCompleted);

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _pollTimer.Tick += async (_, _) => await PollSystemAsync();

        _eqTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _eqTimer.Tick += (_, _) => TickEqualizer();

        _insightsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _insightsTimer.Tick += (_, _) =>
        {
            if (!_isExpanded) return;
            if (_activeTab == "system") _ = RefreshSystemInsightsAsync();
            else if (_activeTab == "ai") _ = RefreshAiSessionsAsync();
        };

        _hoverExpandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_settings.HoverExpandDelayMs) };
        _hoverExpandTimer.Tick += (_, _) =>
        {
            _hoverExpandTimer.Stop();
            SetExpanded(true);
        };

        _leaveCollapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_settings.LeaveCollapseDelayMs) };
        _leaveCollapseTimer.Tick += (_, _) =>
        {
            _leaveCollapseTimer.Stop();
            if (!_isPinnedOpen && !_isDraggingOutFile && !IsUserTyping() && !IsCursorInsideIslandPhysically() && !NativeInterop.IsForegroundDedicatedScreenshotTool())
            {
                SetExpanded(false);
            }
        };

        _hudHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.1) };
        _hudHideTimer.Tick += (_, _) =>
        {
            _hudHideTimer.Stop();
            _isHudVisible = false;
            RefreshVisualState();
        };

        _toastHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _toastHideTimer.Tick += (_, _) =>
        {
            _toastHideTimer.Stop();
            _isToastVisible = false;
            RefreshVisualState();
        };
    }

    private void ApplyThemePalette()
    {
        var palette = ThemeService.ApplyGlobalResources(_settings.ThemePreset);
        IslandShadow.Color = palette.ShadowColor;
        IslandShadow.Opacity = palette.ShadowOpacity;
        UpdateTabHighlight();
        UpdateClipFilterHighlight();
        UpdateSysSubTabHighlight();
        UpdateMicButtonUi();
        UpdatePinButtonUi();
        SelectDraft(_activeDraftIndex);
    }

    private bool IsUserTyping() => NoteEditorBox.IsKeyboardFocusWithin || ClipSearchBox.IsKeyboardFocusWithin;

    private bool IsCursorInsideIslandPhysically()
    {
        try
        {
            if (!IsVisible || IslandBorder.ActualWidth <= 0 || IslandBorder.ActualHeight <= 0) return false;
            var topLeft = IslandBorder.PointToScreen(new Point(0, 0));
            var bottomRight = IslandBorder.PointToScreen(new Point(IslandBorder.ActualWidth, IslandBorder.ActualHeight));
            var pt = Forms.Control.MousePosition;
            return pt.X >= topLeft.X - 6 && pt.X <= bottomRight.X + 6
                && pt.Y >= topLeft.Y - 6 && pt.Y <= bottomRight.Y + 6;
        }
        catch { return false; }
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        PositionTopCenter();
        _hwnd = new WindowInteropHelper(this).Handle;
        NativeInterop.HideFromAltTab(_hwnd);

        if (HwndSource.FromHwnd(_hwnd) is HwndSource source)
        {
            source.AddHook(WndProc);
            NativeInterop.AddClipboardFormatListener(_hwnd);
            RegisterConfiguredHotKeys(notifyOnFailure: true);
        }

        SystemEvents.DisplaySettingsChanged += OnDisplayOrSessionChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;

        InitTrayIcon();
        _downloadsWatcher.Start();
        _pollTimer.Start();
        _insightsTimer.Start();
        _ = PollSystemAsync();
        _ = RefreshAiSessionsAsync();

        if (_settings.AutoCheckUpdatesOnStartup)
        {
            _ = StartupSilentUpdateCheckAsync();
        }
    }

    private async Task StartupSilentUpdateCheckAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(6));
        var result = await UpdateService.CheckForUpdateAsync();
        if (result.Success && result.HasUpdate)
        {
            Dispatcher.Invoke(() =>
            {
                ShowToast("↑", "发现新版", $"v{result.LatestVersion} · 右键更新", isAccentBlue: true, durationSeconds: 3.6);
            });
        }
    }

    private void RegisterConfiguredHotKeys(bool notifyOnFailure = false)
    {
        if (_hwnd == 0) return;
        NativeInterop.UnregisterHotKey(_hwnd, NativeInterop.ToggleIslandHotKeyId);
        NativeInterop.UnregisterHotKey(_hwnd, NativeInterop.ClipDirectHotKeyId);
        NativeInterop.UnregisterHotKey(_hwnd, NativeInterop.NotesDirectHotKeyId);

        var failedKeys = new List<string>();
        var (mods, vk, enabled) = AppSettings.ParseHotKey(_settings.HotKeyPreset);
        if (enabled && !NativeInterop.RegisterHotKey(_hwnd, NativeInterop.ToggleIslandHotKeyId, mods, vk))
        {
            failedKeys.Add(_settings.HotKeyPreset);
            AppLogger.Warn($"全局快捷键注册失败（可能被其他程序占用）: {_settings.HotKeyPreset}");
        }

        if (_settings.EnableDirectHotKeys)
        {
            if (!NativeInterop.RegisterHotKey(_hwnd, NativeInterop.ClipDirectHotKeyId, NativeInterop.ModAlt | NativeInterop.ModShift, NativeInterop.VkV))
            {
                failedKeys.Add("Alt+Shift+V");
                AppLogger.Warn("全局快捷键注册失败: Alt+Shift+V");
            }
            if (!NativeInterop.RegisterHotKey(_hwnd, NativeInterop.NotesDirectHotKeyId, NativeInterop.ModAlt | NativeInterop.ModShift, NativeInterop.VkN))
            {
                failedKeys.Add("Alt+Shift+N");
                AppLogger.Warn("全局快捷键注册失败: Alt+Shift+N");
            }
        }

        if (notifyOnFailure && failedKeys.Count > 0)
        {
            ShowToast("!", "快捷键冲突", $"{string.Join(" / ", failedKeys)} 已被占用", isAccentBlue: true, durationSeconds: 3.2);
        }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_isExpanded) return;

        if (e.Key == Key.Escape)
        {
            _isPinnedOpen = false;
            UpdatePinButtonUi();
            SetExpanded(false);
            e.Handled = true;
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            string? targetTab = e.Key switch
            {
                Key.D1 => "apps",
                Key.D2 => "ai",
                Key.D3 => "system",
                Key.D4 => "clip",
                Key.D5 => "shelf",
                Key.D6 => "notes",
                _ => null
            };
            if (targetTab != null)
            {
                SwitchToTab(targetTab);
                e.Handled = true;
            }
        }
    }

    private void SwitchToTab(string tab)
    {
        _activeTab = tab;
        UpdateTabHighlight();
        UpdateTopAiBannerVisibility();
        if (tab == "system") _ = RefreshSystemInsightsAsync();
        else if (tab == "ai") _ = RefreshAiSessionsAsync();
        else if (tab == "notes") Dispatcher.BeginInvoke(() => NoteEditorBox.Focus());
    }

    private void OpenSettingsWindow()
    {
        SetExpanded(false);
        if (_settingsWindow != null && _settingsWindow.IsLoaded)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settings, ApplyLiveSettings, () => _ = CheckUpdateAsync());
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ApplyLiveSettings(AppSettings updated)
    {
        _settings = updated;
        _hoverExpandTimer.Interval = TimeSpan.FromMilliseconds(_settings.HoverExpandDelayMs);
        _leaveCollapseTimer.Interval = TimeSpan.FromMilliseconds(_settings.LeaveCollapseDelayMs);
        if (!_settings.HideOnFullscreen && _isHiddenForFullscreen)
        {
            _isHiddenForFullscreen = false;
            Show();
        }
        RegisterConfiguredHotKeys(notifyOnFailure: true);
        ApplyThemePalette();
        PositionTopCenter();
        RefreshVisualState();
    }

    private void OnDisplayOrSessionChanged(object? sender, EventArgs e) => ScheduleRecenter();
    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) ScheduleRecenter(); }
    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionUnlock) ScheduleRecenter(); }

    private void ScheduleRecenter()
    {
        Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(350);
            PositionTopCenter();
        });
    }

    private void LoadQuickApps()
    {
        _quickApps.Clear();
        foreach (var app in QuickLaunchService.Load()) _quickApps.Add(app);
        AppsHeaderText.Text = $"常用应用 · {_quickApps.Count}";
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeInterop.WmClipboardUpdate)
        {
            Dispatcher.BeginInvoke(HandleClipboardChanged);
        }
        else if (msg == NativeInterop.WmHotKey)
        {
            int id = wParam.ToInt32();
            if (id == NativeInterop.ToggleIslandHotKeyId)
            {
                handled = true;
                Dispatcher.BeginInvoke(() =>
                {
                    if (!IsVisible) { PositionTopCenter(); Show(); }
                    SetExpanded(!_isExpanded);
                    if (_isExpanded) Activate();
                });
            }
            else if (id == NativeInterop.ClipDirectHotKeyId)
            {
                handled = true;
                Dispatcher.BeginInvoke(() =>
                {
                    if (!IsVisible) { PositionTopCenter(); Show(); }
                    SwitchToTab("clip");
                    SetExpanded(true);
                    Activate();
                    ClipSearchBox.Focus();
                });
            }
            else if (id == NativeInterop.NotesDirectHotKeyId)
            {
                handled = true;
                Dispatcher.BeginInvoke(() =>
                {
                    if (!IsVisible) { PositionTopCenter(); Show(); }
                    SwitchToTab("notes");
                    SetExpanded(true);
                    Activate();
                    NoteEditorBox.Focus();
                });
            }
        }
        return nint.Zero;
    }

    private void ShowToast(string icon, string title, string detail, bool isAccentBlue, double durationSeconds = 2.0)
    {
        ToastIconText.Text = icon;
        ToastIconText.Foreground = isAccentBlue ? FrozenToastBlueFg : FrozenToastGreenFg;
        ToastBadge.Background = isAccentBlue ? FrozenToastBlueBg : FrozenToastGreenBg;
        ToastTitleText.Text = title;
        ToastTitleText.Foreground = isAccentBlue ? FrozenToastBlueFg : FrozenToastGreenFg;

        _toastHasDetail = !string.IsNullOrWhiteSpace(detail);
        ToastDetailText.Text = detail;
        ToastDetailText.Visibility = _toastHasDetail ? Visibility.Visible : Visibility.Collapsed;

        if (!_isExpanded)
        {
            _isHudVisible = false;
            _isToastVisible = true;
            _toastHideTimer.Stop();
            _toastHideTimer.Interval = TimeSpan.FromSeconds(durationSeconds);
            _toastHideTimer.Start();
            RefreshVisualState();
        }
    }

    private void PositionTopCenter()
    {
        var screens = Forms.Screen.AllScreens;
        if (screens.Length == 0)
        {
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2.0;
            Top = 0;
            return;
        }

        int idx = Math.Clamp(_settings.MonitorIndex, 0, screens.Length - 1);
        var bounds = screens[idx].Bounds;

        // 按目标显示器独立查询 Per-Monitor DPI，解决多屏异构缩放下的水平居中偏移
        var (scaleX, scaleY) = NativeInterop.GetMonitorDpiScale(
            bounds.Left + bounds.Width / 2,
            bounds.Top + bounds.Height / 2);

        if (scaleX > 0.1 && scaleY > 0.1)
        {
            double dipLeft = bounds.Left / scaleX;
            double dipTop = bounds.Top / scaleY;
            double dipWidth = bounds.Width / scaleX;
            Left = dipLeft + (dipWidth - Width) / 2.0;
            Top = dipTop;
            return;
        }

        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            var transform = source.CompositionTarget.TransformFromDevice;
            var topLeft = transform.Transform(new Point(bounds.Left, bounds.Top));
            var bottomRight = transform.Transform(new Point(bounds.Right, bounds.Bottom));
            Left = topLeft.X + ((bottomRight.X - topLeft.X) - Width) / 2.0;
            Top = topLeft.Y;
        }
        else
        {
            Left = bounds.Left + (bounds.Width - Width) / 2.0;
            Top = bounds.Top;
        }
    }

    private void InitTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("展开 / 收起 Pillux", null, (_, _) => Dispatcher.Invoke(() =>
        {
            Show();
            SetExpanded(!_isExpanded);
        }));
        menu.Items.Add("设置...", null, (_, _) => Dispatcher.Invoke(OpenSettingsWindow));
        menu.Items.Add("检查更新", null, (_, _) => Dispatcher.Invoke(() => _ = CheckUpdateAsync()));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("显示 / 隐藏", null, (_, _) => Dispatcher.Invoke(() =>
        {
            if (IsVisible) Hide();
            else { PositionTopCenter(); Show(); }
        }));
        menu.Items.Add("退出 Pillux", null, (_, _) => Dispatcher.Invoke(ShutdownApp));

        System.Drawing.Icon? icon = null;
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/icon.ico");
            var streamInfo = System.Windows.Application.GetResourceStream(uri);
            if (streamInfo != null) icon = new System.Drawing.Icon(streamInfo.Stream);
        }
        catch { icon = System.Drawing.SystemIcons.Application; }

        _trayIcon = new Forms.NotifyIcon
        {
            Text = $"Pillux v{UpdateService.GetCurrentVersionString()}",
            Icon = icon ?? System.Drawing.SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                Dispatcher.Invoke(() =>
                {
                    if (!IsVisible) Show();
                    SetExpanded(!_isExpanded);
                });
            }
        };
    }

    private async Task CheckUpdateAsync()
    {
        if (_isDownloadingUpdate) return;
        SetExpanded(false);
        ShowToast("↻", "检查更新", "正在连接 GitHub...", isAccentBlue: true, durationSeconds: 2.5);

        var result = await UpdateService.CheckForUpdateAsync();
        if (!result.Success)
        {
            ShowToast("!", "检查失败", result.ErrorMessage ?? "网络异常", isAccentBlue: true, durationSeconds: 2.4);
            return;
        }

        if (!result.HasUpdate)
        {
            ShowToast("✓", "已是最新", $"v{result.CurrentVersion}", isAccentBlue: false, durationSeconds: 2.0);
            return;
        }

        ShowToast("↑", "发现新版", $"v{result.LatestVersion}", isAccentBlue: true, durationSeconds: 2.5);
        bool canHotReplace = UpdateService.CanWriteToCurrentDirectory() && !string.IsNullOrWhiteSpace(result.PortableDownloadUrl);
        var modeTip = canHotReplace
            ? "点击「是」将在后台下载并自动静默替换重启，无需手动停止或走安装向导。"
            : "点击「是」将在后台下载新版安装向导并自动启动升级。";

        var answer = MessageBox.Show(
            $"发现新版本 v{result.LatestVersion}（当前版本 v{result.CurrentVersion}）\n\n{modeTip}",
            "Pillux - 发现更新",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);

        if (answer != MessageBoxResult.Yes) return;

        var targetDownload = canHotReplace
            ? result.PortableDownloadUrl
            : (!string.IsNullOrWhiteSpace(result.InstallerDownloadUrl) ? result.InstallerDownloadUrl : result.PortableDownloadUrl);

        if (!string.IsNullOrWhiteSpace(targetDownload))
        {
            _isDownloadingUpdate = true;
            var progress = new Progress<int>(pct => ShowHud("⬇", pct, HudStyle.Volume, autoHide: false));
            ShowHud("⬇", 0, HudStyle.Volume, autoHide: false);
            var localExe = await UpdateService.DownloadFileAsync(targetDownload, progress);
            _isDownloadingUpdate = false;
            _isHudVisible = false;
            RefreshVisualState();

            if (!string.IsNullOrEmpty(localExe) && File.Exists(localExe))
            {
                var verified = await UpdateService.VerifyChecksumIfAvailableAsync(localExe, targetDownload, result.ChecksumsDownloadUrl);
                if (!verified)
                {
                    try { File.Delete(localExe); } catch { }
                    ShowToast("!", "校验失败", "更新文件损坏，请重试", isAccentBlue: true, durationSeconds: 3.0);
                    return;
                }

                if (canHotReplace && UpdateService.LaunchSeamlessSelfReplace(localExe))
                {
                    ShutdownApp();
                    return;
                }
                try { Process.Start(new ProcessStartInfo(localExe) { UseShellExecute = true }); return; }
                catch (Exception ex) { AppLogger.Error("启动更新安装程序失败", ex); }
            }
            ShowToast("!", "下载失败", "已切换浏览器打开", isAccentBlue: true, durationSeconds: 2.2);
        }

        try { Process.Start(new ProcessStartInfo(result.ReleasePageUrl) { UseShellExecute = true }); }
        catch { }
    }

    private void UpdateAiBarBreathing(bool active)
    {
        if (active && !_isAiGlowAnimating)
        {
            _isAiGlowAnimating = true;
            var anim = new DoubleAnimation(0.4, 1.0, TimeSpan.FromMilliseconds(900))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            DockedAccentLine.BeginAnimation(OpacityProperty, anim);
        }
        else if (!active && _isAiGlowAnimating)
        {
            _isAiGlowAnimating = false;
            DockedAccentLine.BeginAnimation(OpacityProperty, null);
            DockedAccentLine.Opacity = 1.0;
        }
    }

    private async Task PollSystemAsync()
    {
        if (_pollInFlight) return;
        _pollInFlight = true;
        try
        {
            _pollTickCount++;

            var fullscreen = _settings.HideOnFullscreen && !_isExpanded && NativeInterop.IsFullscreenBusy();
            if (fullscreen && !_isHiddenForFullscreen)
            {
                _isHiddenForFullscreen = true;
                _visualizer.Stop();
                _eqTimer.Stop();
                Hide();
                return;
            }
            if (!fullscreen && _isHiddenForFullscreen)
            {
                _isHiddenForFullscreen = false;
                PositionTopCenter();
                Show();
            }
            if (_isHiddenForFullscreen) return;

            IdleClockText.Text = DateTime.Now.ToString("HH:mm");

            bool needPerf = _isExpanded;
            bool needBrightness = _settings.ShowSystemHud && (_pollTickCount % 3 == 1);

            var (audio, power, micMuted, perf, brightness) = await Task.Run(() =>
            {
                var a = NativeInterop.ReadAudioStatus();
                var p = NativeInterop.ReadPowerStatus();
                var m = NativeInterop.ReadMicMuted();
                var pf = needPerf ? NativeInterop.ReadPerfSnapshot() : null;
                var br = (needBrightness && p.BatteryPercent >= 0) ? NativeInterop.ReadScreenBrightness() : -1;
                return (a, p, m, pf, br);
            });

            if (perf != null)
            {
                if (perf.TotalMemoryGb > 0) _lastTotalMemoryGb = perf.TotalMemoryGb;
                SysCpuText.Text = $"{perf.CpuPercent}%";
                NetDownText.Text = $"↓ {FormatSpeed(perf.DownloadBytesPerSec)}";
                NetUpText.Text = $"↑ {FormatSpeed(perf.UploadBytesPerSec)}";
                UpdateMemoryRing(perf.MemoryPercent, perf.UsedMemoryGb, perf.TotalMemoryGb);
                PushCpuSparklineSample(perf.CpuPercent);
            }

            // 每 10 轮（约 5~10 秒）静默刷新一次 AI 活跃状态，驱动顶部细条呼吸微光
            if (_pollTickCount % 10 == 0)
            {
                _ = RefreshAiSessionsAsync();
            }

            if (micMuted.HasValue && micMuted.Value != _micMuted)
            {
                _micMuted = micMuted.Value;
                UpdateMicButtonUi();
            }

            if (_isExpanded)
            {
                _updatingVolumeSlider = true;
                VolumeSlider.Value = audio.IsMuted ? 0 : audio.VolumePercent;
                VolIconText.Text = audio.IsMuted || audio.VolumePercent == 0 ? "🔇" : "🔊";
                _updatingVolumeSlider = false;

                if (power.BatteryPercent >= 0)
                {
                    BatteryText.Visibility = Visibility.Visible;
                    BatteryText.Text = $"{(power.IsCharging ? "⚡" : "🔋")} {power.BatteryPercent}%";
                }
                else
                {
                    BatteryText.Visibility = Visibility.Collapsed;
                }
            }

            if (_settings.ShowAudioDeviceToast
                && !string.IsNullOrWhiteSpace(audio.DeviceName)
                && !string.IsNullOrWhiteSpace(_lastAudioDeviceName)
                && !string.Equals(audio.DeviceName, _lastAudioDeviceName, StringComparison.Ordinal))
            {
                var shortDev = audio.DeviceName.Length > 22 ? audio.DeviceName[..22] + "…" : audio.DeviceName;
                ShowToast("🎧", "已连接", shortDev, isAccentBlue: true, durationSeconds: 2.6);
            }
            else if (_settings.ShowSystemHud && _lastVolume.HasValue && (_lastVolume.Value != audio.VolumePercent || _lastMuted != audio.IsMuted))
            {
                ShowHud(audio.IsMuted ? "🔇" : "🔊", audio.IsMuted ? 0 : audio.VolumePercent, HudStyle.Volume);
            }
            else if (_settings.ShowSystemHud && brightness >= 0 && _lastBrightness.HasValue && _lastBrightness.Value != brightness)
            {
                ShowHud("☀", brightness, HudStyle.Brightness);
            }
            else if (_settings.ShowSystemHud && _lastCharging.HasValue && _lastCharging.Value != power.IsCharging && power.BatteryPercent >= 0)
            {
                ShowHud(power.IsCharging ? "⚡" : "🔋", power.BatteryPercent, HudStyle.Battery);
            }

            _lastAudioDeviceName = audio.DeviceName;
            _lastVolume = audio.VolumePercent;
            _lastMuted = audio.IsMuted;
            _lastCharging = power.IsCharging;
            if (brightness >= 0) _lastBrightness = brightness;

            _media = await _mediaService.GetSnapshotAsync();
            ApplyMediaUi();
            RefreshVisualState();

            var targetInterval = (_isExpanded || (_media.HasSession && _media.IsPlaying))
                ? TimeSpan.FromMilliseconds(500)
                : TimeSpan.FromMilliseconds(1000);
            if (_pollTimer.Interval != targetInterval) _pollTimer.Interval = targetInterval;
        }
        finally
        {
            _pollInFlight = false;
        }
    }

    private void ApplyMediaUi()
    {
        CompactTitleText.Text = _media.Title;
        ExpandedTitleText.Text = _media.Title;
        ExpandedArtistText.Text = string.IsNullOrWhiteSpace(_media.Artist) ? "Windows 媒体会话" : _media.Artist;
        PlayPauseBtn.Content = _media.IsPlaying ? "⏸" : "▶";

        CompactAlbumImage.Source = _media.Thumbnail;
        ExpandedAlbumImage.Source = _media.Thumbnail;

        MediaTimeText.Text = $"{FormatDuration(_media.PositionSeconds)} / {FormatDuration(_media.DurationSeconds)}";

        var trackWidth = MediaProgressTrack.ActualWidth > 10 ? MediaProgressTrack.ActualWidth : 380.0;
        var ratio = _media.DurationSeconds > 0 ? Math.Clamp(_media.PositionSeconds / _media.DurationSeconds, 0, 1) : 0;
        MediaProgressFill.Width = Math.Round(ratio * trackWidth);

        if (_media.AccentColor is Color accent && _lastAppliedAccent != accent)
        {
            _lastAppliedAccent = accent;
            var lighter = Color.FromRgb(
                (byte)Math.Min(255, accent.R + 48),
                (byte)Math.Min(255, accent.G + 48),
                (byte)Math.Min(255, accent.B + 48));
            _cachedMediaAccentBrush = CreateFrozenGradient(accent, lighter);
            _cachedEq1Brush = CreateFrozenBrush(accent);
            _cachedEq2Brush = CreateFrozenBrush(lighter);
            MediaProgressFill.Background = _cachedMediaAccentBrush;
            EqBar1.Background = _cachedEq1Brush;
            EqBar2.Background = _cachedEq2Brush;
        }
    }

    private enum HudStyle { Volume, Battery, Brightness }

    private void ShowHud(string icon, int percent, HudStyle style, bool autoHide = true)
    {
        if (_isExpanded && autoHide) return;

        HudIconText.Text = icon;
        HudPercentText.Text = $"{percent}%";
        HudProgressFill.Width = Math.Round((Math.Clamp(percent, 0, 100) / 100.0) * 140.0);
        HudProgressFill.Background = style switch
        {
            HudStyle.Battery => FrozenHudBatteryBrush,
            HudStyle.Brightness => FrozenHudBrightnessBrush,
            _ => FrozenHudVolumeBrush
        };

        _isToastVisible = false;
        _isHudVisible = true;
        _hudHideTimer.Stop();
        if (autoHide) _hudHideTimer.Start();
        RefreshVisualState();
    }

    private void RefreshVisualState()
    {
        if (_isExpanded)
        {
            DockedBarView.Visibility = Visibility.Collapsed;
            IdleView.Visibility = Visibility.Collapsed;
            CompactMediaView.Visibility = Visibility.Collapsed;
            HudView.Visibility = Visibility.Collapsed;
            ToastView.Visibility = Visibility.Collapsed;
            ExpandedView.Visibility = Visibility.Visible;
            AnimateIsland(684, 412, new CornerRadius(24), topMargin: 8, isDockedBar: false);
            UpdateVisualizerRunningState();
            return;
        }

        ExpandedView.Visibility = Visibility.Collapsed;

        if (_isToastVisible)
        {
            DockedBarView.Visibility = Visibility.Collapsed;
            IdleView.Visibility = Visibility.Collapsed;
            CompactMediaView.Visibility = Visibility.Collapsed;
            HudView.Visibility = Visibility.Collapsed;
            ToastView.Visibility = Visibility.Visible;
            AnimateIsland(_toastHasDetail ? 296 : 136, 38, new CornerRadius(19), topMargin: 8, isDockedBar: false);
            UpdateVisualizerRunningState();
            return;
        }

        ToastView.Visibility = Visibility.Collapsed;

        if (_isHudVisible)
        {
            DockedBarView.Visibility = Visibility.Collapsed;
            IdleView.Visibility = Visibility.Collapsed;
            CompactMediaView.Visibility = Visibility.Collapsed;
            HudView.Visibility = Visibility.Visible;
            AnimateIsland(246, 40, new CornerRadius(20), topMargin: 8, isDockedBar: false);
            UpdateVisualizerRunningState();
            return;
        }

        HudView.Visibility = Visibility.Collapsed;

        if (_settings.AutoDockIdle)
        {
            IdleView.Visibility = Visibility.Collapsed;
            CompactMediaView.Visibility = Visibility.Collapsed;
            DockedBarView.Visibility = Visibility.Visible;

            if (_micMuted)
            {
                DockedAccentLine.Background = FrozenMuteLineBrush;
                DockedAccentLine.Width = 42;
                UpdateAiBarBreathing(false);
            }
            else if (_hasActiveAiSession)
            {
                DockedAccentLine.Background = FrozenAiActiveLineBrush;
                DockedAccentLine.Width = 62;
                UpdateAiBarBreathing(true);
            }
            else if (_media.HasSession && _media.IsPlaying && _cachedMediaAccentBrush != null)
            {
                DockedAccentLine.Background = _cachedMediaAccentBrush;
                DockedAccentLine.Width = 54;
                UpdateAiBarBreathing(false);
            }
            else
            {
                DockedAccentLine.Background = ThemeService.GetPalette(_settings.ThemePreset).AccentLineBrush;
                DockedAccentLine.Width = 44;
                UpdateAiBarBreathing(false);
            }

            double dockW = _settings.DockedBarWidth;
            double dockH = _settings.DockedBarHeight;
            double dockRadius = Math.Min(dockH, 8);
            AnimateIsland(dockW, dockH, new CornerRadius(0, 0, dockRadius, dockRadius), topMargin: 0, isDockedBar: true);
            UpdateVisualizerRunningState();
            return;
        }

        DockedBarView.Visibility = Visibility.Collapsed;

        if (_media.HasSession)
        {
            IdleView.Visibility = Visibility.Collapsed;
            CompactMediaView.Visibility = Visibility.Visible;
            AnimateIsland(260, 40, new CornerRadius(20), topMargin: 8, isDockedBar: false);
            UpdateVisualizerRunningState();
            return;
        }

        CompactMediaView.Visibility = Visibility.Collapsed;
        IdleView.Visibility = Visibility.Visible;
        IdleRightBadge.Text = "Pillux";
        AnimateIsland(166, 38, new CornerRadius(19), topMargin: 8, isDockedBar: false);
        UpdateVisualizerRunningState();
    }

    private void UpdateVisualizerRunningState()
    {
        bool shouldRun = CompactMediaView.Visibility == Visibility.Visible && _media.IsPlaying && IsVisible;
        if (shouldRun)
        {
            if (!_visualizer.IsRunning) _visualizer.Start();
            if (!_eqTimer.IsEnabled) _eqTimer.Start();
        }
        else
        {
            if (_eqTimer.IsEnabled) _eqTimer.Stop();
            if (_visualizer.IsRunning) _visualizer.Stop();
        }
    }

    private void AnimateIsland(double targetWidth, double targetHeight, CornerRadius targetRadius, double topMargin, bool isDockedBar)
    {
        var duration = TimeSpan.FromMilliseconds(220);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        if (Math.Abs(_animTargetWidth - targetWidth) > 0.5)
        {
            _animTargetWidth = targetWidth;
            IslandBorder.BeginAnimation(WidthProperty, new DoubleAnimation(targetWidth, duration) { EasingFunction = ease });
        }
        if (Math.Abs(_animTargetHeight - targetHeight) > 0.5)
        {
            _animTargetHeight = targetHeight;
            IslandBorder.BeginAnimation(HeightProperty, new DoubleAnimation(targetHeight, duration) { EasingFunction = ease });
        }
        if (Math.Abs(_animTargetTopMargin - topMargin) > 0.5)
        {
            _animTargetTopMargin = topMargin;
            IslandBorder.BeginAnimation(MarginProperty, new ThicknessAnimation(new Thickness(0, topMargin, 0, 0), duration) { EasingFunction = ease });
        }

        IslandBorder.CornerRadius = targetRadius;
        IslandBorder.BorderThickness = isDockedBar ? new Thickness(1, 0, 1, 1) : new Thickness(1);
    }

    private void SetExpanded(bool expanded)
    {
        if (_isExpanded == expanded) return;
        _isExpanded = expanded;
        if (expanded)
        {
            _isHudVisible = false;
            _isToastVisible = false;
            if (_activeTab == "system") _ = RefreshSystemInsightsAsync();
            else if (_activeTab == "ai") _ = RefreshAiSessionsAsync();
        }
        else
        {
            _hoverExpandTimer.Stop();
            _leaveCollapseTimer.Stop();
            _suppressHoverUntilUtc = DateTime.UtcNow.AddMilliseconds(450);
            FlushNotesIfDirty();
        }
        RefreshVisualState();
    }

    private void TickEqualizer()
    {
        if (CompactMediaView.Visibility != Visibility.Visible) return;
        if (!_media.IsPlaying)
        {
            EqBar1.Height = 3.5; EqBar2.Height = 5.5; EqBar3.Height = 3.5; EqBar4.Height = 4.5;
            return;
        }
        _visualizer.CopyLevels(_eqLevelsBuffer);
        EqBar1.Height = 3 + _eqLevelsBuffer[0] * 11;
        EqBar2.Height = 3 + _eqLevelsBuffer[1] * 11;
        EqBar3.Height = 3 + _eqLevelsBuffer[2] * 11;
        EqBar4.Height = 3 + _eqLevelsBuffer[3] * 11;
    }

    private static string FormatDuration(double secs)
    {
        var safe = Math.Max(0, (int)Math.Floor(secs));
        return $"{safe / 60:D2}:{safe % 60:D2}";
    }

    private void UpdateTabHighlight()
    {
        var palette = ThemeService.GetPalette(_settings.ThemePreset);
        var activeBg = ThemeService.MakeFrozen(palette.ActiveTabBg);
        var activeFg = ThemeService.MakeFrozen(palette.TextPrimary);
        var idleBg = Brushes.Transparent;
        var idleFg = ThemeService.MakeFrozen(palette.TextSecondary);

        void SetTab(System.Windows.Controls.Button btn, string key, UIElement panel)
        {
            bool active = _activeTab == key;
            btn.Background = active ? activeBg : idleBg;
            btn.Foreground = active ? activeFg : idleFg;
            panel.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }

        SetTab(NavAppsBtn, "apps", AppsPanel);
        SetTab(NavAiBtn, "ai", AiPanel);
        SetTab(NavSysBtn, "system", SystemPanel);
        SetTab(NavClipBtn, "clip", ClipboardPanel);
        SetTab(NavShelfBtn, "shelf", ShelfPanel);
        SetTab(NavNotesBtn, "notes", NotesPanel);
    }

    private void UpdatePinButtonUi()
    {
        if (_isPinnedOpen)
        {
            PinWindowBtn.Background = FrozenPinActiveBg;
            PinWindowBtn.Foreground = FrozenPinActiveFg;
        }
        else
        {
            PinWindowBtn.SetResourceReference(BackgroundProperty, "ThemeControlBgBrush");
            PinWindowBtn.SetResourceReference(ForegroundProperty, "ThemeTextSecondaryBrush");
        }
    }

    private void UpdateMicButtonUi()
    {
        var palette = ThemeService.GetPalette(_settings.ThemePreset);
        if (_micMuted)
        {
            MicMuteBtn.Content = "🔇";
            MicMuteBtn.Background = palette.IsLight ? FrozenMicMutedLightBg : FrozenMicMutedDarkBg;
            MicMuteBtn.Foreground = palette.IsLight ? FrozenMicMutedLightFg : FrozenMicMutedDarkFg;
        }
        else
        {
            MicMuteBtn.Content = "🎤";
            MicMuteBtn.SetResourceReference(BackgroundProperty, "ThemeControlBgBrush");
            MicMuteBtn.SetResourceReference(ForegroundProperty, "ThemeTextSecondaryBrush");
        }
    }

    private void IslandBorder_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _leaveCollapseTimer.Stop();
        if (!_isExpanded && DateTime.UtcNow >= _suppressHoverUntilUtc) _hoverExpandTimer.Start();
    }

    private void IslandBorder_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hoverExpandTimer.Stop();
        if (_isExpanded && !_isPinnedOpen && !_isDraggingOutFile && !IsUserTyping()) _leaveCollapseTimer.Start();
    }

    private void IslandBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isExpanded)
        {
            _hoverExpandTimer.Stop();
            SetExpanded(true);
        }
    }

    private void IslandBorder_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_isExpanded) return;
        e.Handled = true;
        _hoverExpandTimer.Stop();
        _suppressHoverUntilUtc = DateTime.UtcNow.AddMilliseconds(450);

        var current = _lastVolume ?? NativeInterop.ReadAudioStatus().VolumePercent;
        var next = Math.Clamp(current + (e.Delta > 0 ? 4 : -4), 0, 100);
        _lastVolume = next;
        _lastMuted = next == 0;
        NativeInterop.WriteSystemVolume(next);
        ShowHud(next == 0 ? "🔇" : "🔊", next, HudStyle.Volume);
    }

    // 导航与右键菜单
    private void MenuToggleExpand_Click(object sender, RoutedEventArgs e) => SetExpanded(!_isExpanded);
    private void MenuOpenSettings_Click(object sender, RoutedEventArgs e) { e.Handled = true; OpenSettingsWindow(); }
    private void MenuCheckUpdate_Click(object sender, RoutedEventArgs e) => _ = CheckUpdateAsync();
    private void MenuHide_Click(object sender, RoutedEventArgs e) => Hide();
    private void MenuExit_Click(object sender, RoutedEventArgs e) => ShutdownApp();
    private void CollapseBtn_Click(object sender, RoutedEventArgs e) { e.Handled = true; _isPinnedOpen = false; UpdatePinButtonUi(); SetExpanded(false); }
    private void PinWindowBtn_Click(object sender, RoutedEventArgs e) { e.Handled = true; _isPinnedOpen = !_isPinnedOpen; UpdatePinButtonUi(); }

    private void NavAppsBtn_Click(object sender, RoutedEventArgs e) => SwitchToTab("apps");
    private void NavAiBtn_Click(object sender, RoutedEventArgs e) => SwitchToTab("ai");
    private void NavSysBtn_Click(object sender, RoutedEventArgs e) => SwitchToTab("system");
    private void NavClipBtn_Click(object sender, RoutedEventArgs e) => SwitchToTab("clip");
    private void NavShelfBtn_Click(object sender, RoutedEventArgs e) => SwitchToTab("shelf");
    private void NavNotesBtn_Click(object sender, RoutedEventArgs e) => SwitchToTab("notes");

    // 底部音乐条控制
    private async void PrevBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.SendCommandAsync("previous");
    private async void PlayPauseBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.SendCommandAsync("play_pause");
    private async void NextBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.SendCommandAsync("next");

    private async void MediaProgressTrack_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_media.DurationSeconds <= 0 || MediaProgressTrack.ActualWidth <= 0) return;
        var ratio = Math.Clamp(e.GetPosition(MediaProgressTrack).X / MediaProgressTrack.ActualWidth, 0, 1);
        var targetSecs = ratio * _media.DurationSeconds;
        await _mediaService.SeekAsync(targetSecs);
        MediaTimeText.Text = $"{FormatDuration(targetSecs)} / {FormatDuration(_media.DurationSeconds)}";
        MediaProgressFill.Width = Math.Round(ratio * MediaProgressTrack.ActualWidth);
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVolumeSlider || !IsLoaded) return;
        var v = (int)Math.Round(e.NewValue);
        VolIconText.Text = v == 0 ? "🔇" : "🔊";
        NativeInterop.WriteSystemVolume(v);
    }

    // 常用应用页
    private void ManageAppsBtn_Click(object sender, RoutedEventArgs e)
    {
        _isManageAppsMode = !_isManageAppsMode;
        ManageAppsBtn.Content = _isManageAppsMode ? "完成" : "管理";
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ManageAppsVisibility)));
    }

    private void AddQuickAppBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择要添加到 Pillux 的常用应用",
            Filter = "应用程序与快捷方式 (*.exe;*.lnk)|*.exe;*.lnk|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            _quickApps.Add(new QuickAppItem
            {
                Name = Path.GetFileNameWithoutExtension(dlg.FileName),
                ExecutablePath = dlg.FileName,
                IconGlyph = "🚀",
                AppIcon = QuickLaunchService.ExtractIcon(dlg.FileName)
            });
            QuickLaunchService.Save(_quickApps);
            AppsHeaderText.Text = $"常用应用 · {_quickApps.Count}";
        }
    }

    private void QuickAppCard_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_isManageAppsMode) return;
        if (sender is FrameworkElement { Tag: string id })
        {
            var app = _quickApps.FirstOrDefault(x => x.Id == id);
            if (app == null) return;
            var exePath = app.ExecutablePath;
            if (!_isPinnedOpen) SetExpanded(false);
            _ = Task.Run(() =>
            {
                try { Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true }); }
                catch (Exception ex) { AppLogger.Warn($"启动应用失败: {exePath}", ex); }
            });
        }
    }

    private void QuickAppCard_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        RemoveQuickAppById((sender as FrameworkElement)?.Tag as string);
    }

    private void DeleteQuickAppBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        RemoveQuickAppById((sender as FrameworkElement)?.Tag as string);
    }

    private void RemoveQuickAppById(string? id)
    {
        if (string.IsNullOrEmpty(id)) return;
        var app = _quickApps.FirstOrDefault(x => x.Id == id);
        if (app != null)
        {
            _quickApps.Remove(app);
            QuickLaunchService.Save(_quickApps);
            AppsHeaderText.Text = $"常用应用 · {_quickApps.Count}";
        }
    }

    // 顶部快捷工具：截图 / 取色 / 麦克风
    private void ScreenshotBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        SetExpanded(false);
        _ = Task.Run(() => { try { Process.Start(new ProcessStartInfo("ms-screenclip:") { UseShellExecute = true }); } catch { } });
    }

    private void ColorPickerBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        SetExpanded(false);
        var picker = new ColorPickerOverlayWindow(hex =>
        {
            try
            {
                Clipboard.SetText(hex);
                if (_settings.ShowCopyToast) ShowToast("✓", "已复制", hex, isAccentBlue: false, durationSeconds: 1.5);
            }
            catch { }
        });
        picker.Show();
        picker.Activate();
    }

    private void MicMuteBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var next = NativeInterop.ToggleMicMute();
        if (next.HasValue)
        {
            _micMuted = next.Value;
            UpdateMicButtonUi();
        }
    }

    private static string FormatSpeed(double bytesPerSec)
    {
        if (bytesPerSec < 1024) return $"{bytesPerSec:F0} B/s";
        if (bytesPerSec < 1024 * 1024) return $"{bytesPerSec / 1024.0:F0} KB/s";
        return $"{bytesPerSec / (1024.0 * 1024.0):F1} MB/s";
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F1} MB";
    }

    private void ShutdownApp()
    {
        CleanupNative();
        System.Windows.Application.Current.Shutdown();
    }

    private void CleanupNative()
    {
        FlushNotesIfDirty();

        SystemEvents.DisplaySettingsChanged -= OnDisplayOrSessionChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;

        if (_hwnd != 0)
        {
            NativeInterop.RemoveClipboardFormatListener(_hwnd);
            NativeInterop.UnregisterHotKey(_hwnd, NativeInterop.ToggleIslandHotKeyId);
            NativeInterop.UnregisterHotKey(_hwnd, NativeInterop.ClipDirectHotKeyId);
            NativeInterop.UnregisterHotKey(_hwnd, NativeInterop.NotesDirectHotKeyId);
            _hwnd = 0;
        }
        _downloadsWatcher.Dispose();
        _visualizer.Dispose();
        _trayIcon?.Dispose();
    }

    protected override void OnClosed(EventArgs e)
    {
        CleanupNative();
        base.OnClosed(e);
    }
}
