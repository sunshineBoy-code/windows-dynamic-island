using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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
using DataFormats = System.Windows.DataFormats;
using DataObject = System.Windows.DataObject;
using DragDropEffects = System.Windows.DragDropEffects;
using Forms = System.Windows.Forms;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Point = System.Windows.Point;

namespace DynamicIsland;

public partial class MainWindow : Window
{
    private static readonly SolidColorBrush FrozenMuteLineBrush = CreateFrozenBrush(Color.FromRgb(244, 63, 94));
    private static readonly SolidColorBrush FrozenMicMutedLightBg = CreateFrozenBrush(Color.FromArgb(32, 239, 68, 68));
    private static readonly SolidColorBrush FrozenMicMutedLightFg = CreateFrozenBrush(Color.FromRgb(220, 38, 38));
    private static readonly SolidColorBrush FrozenMicMutedDarkBg = CreateFrozenBrush(Color.FromArgb(65, 244, 63, 94));
    private static readonly SolidColorBrush FrozenMicMutedDarkFg = CreateFrozenBrush(Color.FromRgb(253, 164, 175));
    private static readonly LinearGradientBrush FrozenHudBatteryBrush = CreateFrozenGradient(Color.FromRgb(52, 211, 153), Color.FromRgb(45, 212, 191));
    private static readonly LinearGradientBrush FrozenHudBrightnessBrush = CreateFrozenGradient(Color.FromRgb(251, 191, 36), Color.FromRgb(253, 224, 71));
    private static readonly LinearGradientBrush FrozenHudVolumeBrush = CreateFrozenGradient(Color.FromRgb(0, 122, 255), Color.FromRgb(90, 200, 250));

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

    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _eqTimer;
    private readonly DispatcherTimer _insightsTimer;
    private readonly DispatcherTimer _hoverExpandTimer;
    private readonly DispatcherTimer _leaveCollapseTimer;
    private readonly DispatcherTimer _hudHideTimer;
    private readonly DispatcherTimer _toastHideTimer;

    private AppSettings _settings = new();
    private SettingsWindow? _settingsWindow;
    private Forms.NotifyIcon? _trayIcon;
    private nint _hwnd;

    private string[] _noteDrafts = new string[NotesService.DraftCount];
    private int _activeDraftIndex;
    private bool _loadingDraft;

    private bool _isExpanded;
    private bool _isHudVisible;
    private bool _isToastVisible;
    private bool _toastHasDetail;
    private bool _isHiddenForFullscreen;
    private bool _updatingVolumeSlider;
    private bool _isDraggingOutFile;
    private bool _isDownloadingUpdate;
    private bool _micMuted;
    private Point _dragStartPoint;
    private string _activeTab = "media";
    private double _animTargetWidth = -1;
    private double _animTargetHeight = -1;
    private double _animTargetTopMargin = -1;
    private DateTime _suppressHoverUntilUtc = DateTime.MinValue;
    private bool _pollInFlight;
    private int _pollTickCount;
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

    public MainWindow()
    {
        InitializeComponent();
        _settings = SettingsService.Load();

        ShelfItemsControl.ItemsSource = _shelfItems;
        ClipItemsControl.ItemsSource = _filteredClipboardItems;
        QuickAppsControl.ItemsSource = _quickApps;
        MemRankingControl.ItemsSource = _memRanking;
        TcpPortsControl.ItemsSource = _tcpPorts;

        LoadQuickApps();
        LoadPersistedClipboard();
        LoadNotes();
        ApplyThemePalette();
        UpdateTabHighlight();

        _downloadsWatcher = new DownloadsWatcherService(OnBrowserDownloadCompleted);

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _pollTimer.Tick += async (_, _) => await PollSystemAsync();

        _eqTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _eqTimer.Tick += (_, _) => TickEqualizer();

        _insightsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _insightsTimer.Tick += (_, _) =>
        {
            if (_isExpanded && _activeTab == "system")
            {
                _ = RefreshSystemInsightsAsync();
            }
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
            if (!_isDraggingOutFile && !IsUserTyping() && !IsCursorInsideIslandPhysically() && !NativeInterop.IsForegroundScreenshotTool())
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
        UpdateMicButtonUi();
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
        catch
        {
            return false;
        }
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
            RegisterConfiguredHotKeys();
        }

        SystemEvents.DisplaySettingsChanged += OnDisplayOrSessionChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;

        InitTrayIcon();
        _downloadsWatcher.Start();
        _pollTimer.Start();
        _insightsTimer.Start();
        _ = PollSystemAsync();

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

    private void RegisterConfiguredHotKeys()
    {
        if (_hwnd == 0) return;
        NativeInterop.UnregisterHotKey(_hwnd, NativeInterop.ToggleIslandHotKeyId);
        NativeInterop.UnregisterHotKey(_hwnd, NativeInterop.ClipDirectHotKeyId);
        NativeInterop.UnregisterHotKey(_hwnd, NativeInterop.NotesDirectHotKeyId);

        var (mods, vk, enabled) = AppSettings.ParseHotKey(_settings.HotKeyPreset);
        if (enabled)
        {
            NativeInterop.RegisterHotKey(_hwnd, NativeInterop.ToggleIslandHotKeyId, mods, vk);
        }

        // 直达剪贴板 (Alt+Shift+V) & 直达便签 (Alt+Shift+N)
        NativeInterop.RegisterHotKey(_hwnd, NativeInterop.ClipDirectHotKeyId, NativeInterop.ModAlt | NativeInterop.ModShift, NativeInterop.VkV);
        NativeInterop.RegisterHotKey(_hwnd, NativeInterop.NotesDirectHotKeyId, NativeInterop.ModAlt | NativeInterop.ModShift, NativeInterop.VkN);
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_isExpanded) return;

        if (e.Key == Key.Escape)
        {
            SetExpanded(false);
            e.Handled = true;
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            string? targetTab = e.Key switch
            {
                Key.D1 => "media",
                Key.D2 => "clip",
                Key.D3 => "shelf",
                Key.D4 => "system",
                Key.D5 => "notes",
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
        if (tab == "system")
        {
            _ = RefreshSystemInsightsAsync();
        }
        else if (tab == "notes")
        {
            Dispatcher.BeginInvoke(() => NoteEditorBox.Focus());
        }
    }

    private void OpenSettingsWindow()
    {
        SetExpanded(false);
        if (_settingsWindow != null && _settingsWindow.IsLoaded)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            _settings,
            ApplyLiveSettings,
            () => _ = CheckUpdateAsync());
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
        RegisterConfiguredHotKeys();
        ApplyThemePalette();
        PositionTopCenter();
        RefreshVisualState();
    }

    private void OnDisplayOrSessionChanged(object? sender, EventArgs e) => ScheduleRecenter();
    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) ScheduleRecenter();
    }
    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionUnlock) ScheduleRecenter();
    }

    private void ScheduleRecenter()
    {
        Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(350);
            PositionTopCenter();
        });
    }

    private void OnBrowserDownloadCompleted(string filePath)
    {
        Dispatcher.BeginInvoke(() =>
        {
            AddPathToShelf(filePath);
            var name = Path.GetFileName(filePath);
            var shortName = name.Length > 20 ? name[..20] + "…" : name;
            ShowToast("⬇", "下载完成", shortName, isAccentBlue: true, durationSeconds: 2.8);
        });
    }

    private void LoadQuickApps()
    {
        _quickApps.Clear();
        foreach (var app in QuickLaunchService.Load())
        {
            _quickApps.Add(app);
        }
    }

    private void LoadNotes()
    {
        _noteDrafts = NotesService.LoadDrafts();
        SelectDraft(0);
    }

    private void SelectDraft(int index)
    {
        _activeDraftIndex = Math.Clamp(index, 0, NotesService.DraftCount - 1);
        _loadingDraft = true;
        NoteEditorBox.Text = _noteDrafts[_activeDraftIndex] ?? string.Empty;
        _loadingDraft = false;

        var palette = ThemeService.GetPalette(_settings.ThemePreset);
        var activeBg = new SolidColorBrush(palette.ActiveTabBg);
        var activeFg = new SolidColorBrush(palette.TextPrimary);
        var idleBg = new SolidColorBrush(palette.ControlBg);
        var idleFg = new SolidColorBrush(palette.TextSecondary);
        System.Windows.Controls.Button[] btns = [DraftBtn0, DraftBtn1, DraftBtn2, DraftBtn3, DraftBtn4];
        for (int i = 0; i < btns.Length; i++)
        {
            btns[i].Background = i == _activeDraftIndex ? activeBg : idleBg;
            btns[i].Foreground = i == _activeDraftIndex ? activeFg : idleFg;
        }
    }

    private void LoadPersistedClipboard()
    {
        _allClipboardItems.Clear();
        _allClipboardItems.AddRange(ClipboardHistoryService.Load());
        SortAndSaveClipboard(saveToDisk: false);
    }

    private void SortAndSaveClipboard(bool saveToDisk = true)
    {
        var ordered = _allClipboardItems.OrderByDescending(x => x.IsPinned).ToList();
        _allClipboardItems.Clear();
        _allClipboardItems.AddRange(ordered);
        if (saveToDisk)
        {
            ClipboardHistoryService.Save(_allClipboardItems);
        }
        ApplyClipboardFilter();
    }

    private void ApplyClipboardFilter()
    {
        var query = ClipSearchBox?.Text?.Trim() ?? string.Empty;
        if (ClipSearchPlaceholder != null)
        {
            ClipSearchPlaceholder.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;
        }

        _filteredClipboardItems.Clear();
        foreach (var item in _allClipboardItems)
        {
            if (string.IsNullOrEmpty(query)
                || item.Content.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.KindBadge.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                _filteredClipboardItems.Add(item);
            }
        }
        RefreshClipboardVisibility();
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

    private void HandleClipboardChanged()
    {
        try
        {
            string? textContent = null;
            string kind = "文本";
            string? imagePath = null;
            System.Windows.Media.Imaging.BitmapImage? imageThumb = null;

            if (Clipboard.ContainsText())
            {
                textContent = Clipboard.GetText();
                if (string.IsNullOrWhiteSpace(textContent)) return;
            }
            else if (Clipboard.ContainsImage())
            {
                var bmpSource = Clipboard.GetImage();
                if (bmpSource == null) return;
                var saved = ClipboardHistoryService.SaveClipboardImage(bmpSource);
                if (string.IsNullOrEmpty(saved.FilePath)) return;
                kind = "图片";
                imagePath = saved.FilePath;
                imageThumb = saved.Thumbnail;
                textContent = $"图片 ({bmpSource.PixelWidth}×{bmpSource.PixelHeight})";
            }
            else if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                if (files.Count == 0) return;
                kind = "文件";
                textContent = files.Count == 1
                    ? Path.GetFileName(files[0] ?? string.Empty)
                    : $"{Path.GetFileName(files[0] ?? string.Empty)} 等 {files.Count} 个文件";
            }
            else
            {
                return;
            }

            var preview = textContent.Replace("\r", " ").Replace("\n", " ").Trim();
            if (preview.Length > 38) preview = preview[..38] + "…";

            bool preservePinned = false;
            if (imagePath == null)
            {
                var existing = _allClipboardItems.FirstOrDefault(x => x.ImagePath == null && x.Content == textContent);
                if (existing != null)
                {
                    preservePinned = existing.IsPinned;
                    _allClipboardItems.Remove(existing);
                }
            }

            _allClipboardItems.Insert(0, new ClipboardEntry
            {
                Content = textContent,
                Preview = preview,
                KindBadge = kind,
                TimeLabel = DateTime.Now.ToString("HH:mm"),
                IsPinned = preservePinned,
                ImagePath = imagePath,
                Thumbnail = imageThumb
            });

            while (_allClipboardItems.Count > 50)
            {
                var victim = _allClipboardItems.LastOrDefault(x => !x.IsPinned);
                if (victim == null) break;
                ClipboardHistoryService.DeleteImageFile(victim.ImagePath);
                _allClipboardItems.Remove(victim);
            }

            SortAndSaveClipboard();
            if (_settings.ShowCopyToast)
            {
                ShowToast("✓", "已复制", string.Empty, isAccentBlue: false, durationSeconds: 1.3);
            }
        }
        catch
        {
            // ignore
        }
    }

    private void ShowToast(string icon, string title, string detail, bool isAccentBlue, double durationSeconds = 2.0)
    {
        var accent = isAccentBlue ? Color.FromRgb(56, 189, 248) : Color.FromRgb(52, 211, 153);
        var badgeBg = isAccentBlue ? Color.FromArgb(46, 56, 189, 248) : Color.FromArgb(46, 52, 211, 153);

        ToastIconText.Text = icon;
        ToastIconText.Foreground = new SolidColorBrush(accent);
        ToastBadge.Background = new SolidColorBrush(badgeBg);
        ToastTitleText.Text = title;
        ToastTitleText.Foreground = new SolidColorBrush(accent);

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
        // 精简清爽的 5 项托盘右键菜单（所有细分开关已收归「设置...」）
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
        catch
        {
            icon = System.Drawing.SystemIcons.Application;
        }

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
        var answer = MessageBox.Show(
            $"发现新版本 v{result.LatestVersion}（当前版本 v{result.CurrentVersion}）\n\n点击「是」将在后台下载并自动静默替换重启，无需手动停止或走安装向导。",
            "Pillux - 发现更新",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);

        if (answer != MessageBoxResult.Yes) return;

        // 优先使用便携单文件实现“零打断热替换重启”
        var targetDownload = !string.IsNullOrWhiteSpace(result.PortableDownloadUrl)
            ? result.PortableDownloadUrl
            : result.InstallerDownloadUrl;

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
                if (!string.IsNullOrWhiteSpace(result.PortableDownloadUrl) &&
                    UpdateService.LaunchSeamlessSelfReplace(localExe))
                {
                    ShutdownApp();
                    return;
                }

                try { Process.Start(new ProcessStartInfo(localExe) { UseShellExecute = true }); return; }
                catch { }
            }
            ShowToast("!", "下载失败", "已切换浏览器打开", isAccentBlue: true, durationSeconds: 2.2);
        }

        try { Process.Start(new ProcessStartInfo(result.ReleasePageUrl) { UseShellExecute = true }); }
        catch { }
    }

    private async Task RefreshSystemInsightsAsync()
    {
        var (memList, portList) = await Task.Run(() =>
            (SystemInsightsService.GetTopMemoryProcesses(9), SystemInsightsService.GetListeningTcpPorts(12)));

        _memRanking.Clear();
        foreach (var m in memList) _memRanking.Add(m);

        _tcpPorts.Clear();
        foreach (var p in portList) _tcpPorts.Add(p);
    }

    private async Task PollSystemAsync()
    {
        if (_pollInFlight) return;
        _pollInFlight = true;
        try
        {
            _pollTickCount++;

            // 展开态或正在截图时不自动隐藏，避免给 Pillux 截图时闪烁消失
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

            // 将 COM / 网卡枚举 / WMI 全部放到后台线程池执行，彻底零阻塞 WPF 渲染线程
            var (audio, power, micMuted, perf, brightness) = await Task.Run(() =>
            {
                var a = NativeInterop.ReadAudioStatus();
                var p = NativeInterop.ReadPowerStatus();
                var m = NativeInterop.ReadMicMuted();
                var pf = needPerf ? NativeInterop.ReadPerfSnapshot() : null;
                // 仅对带电池的笔记本设备执行 WMI 亮度查询，台式机零 WMI 开销
                var br = (needBrightness && p.BatteryPercent >= 0) ? NativeInterop.ReadScreenBrightness() : -1;
                return (a, p, m, pf, br);
            });

            if (perf != null)
            {
                NetDownText.Text = $"↓ {FormatSpeed(perf.DownloadBytesPerSec)}";
                NetUpText.Text = $"↑ {FormatSpeed(perf.UploadBytesPerSec)}";
                CpuRamText.Text = $"CPU {perf.CpuPercent}% · RAM {perf.MemoryPercent}%";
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
                VolValueText.Text = $"{(audio.IsMuted ? 0 : audio.VolumePercent)}%";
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

            // 自适应轮询频率：展开或播放媒体时 500ms，空闲收纳态自动降频到 1000ms 省电
            var targetInterval = (_isExpanded || (_media.HasSession && _media.IsPlaying))
                ? TimeSpan.FromMilliseconds(500)
                : TimeSpan.FromMilliseconds(1000);
            if (_pollTimer.Interval != targetInterval)
            {
                _pollTimer.Interval = targetInterval;
            }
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

        MediaPosText.Text = FormatDuration(_media.PositionSeconds);
        MediaDurText.Text = FormatDuration(_media.DurationSeconds);

        var trackWidth = MediaProgressTrack.ActualWidth > 10 ? MediaProgressTrack.ActualWidth : 450.0;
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
            AnimateIsland(572, 322, new CornerRadius(26), topMargin: 8, isDockedBar: false);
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
            }
            else if (_media.HasSession && _media.IsPlaying && _cachedMediaAccentBrush != null)
            {
                DockedAccentLine.Background = _cachedMediaAccentBrush;
                DockedAccentLine.Width = 54;
            }
            else
            {
                DockedAccentLine.Background = ThemeService.GetPalette(_settings.ThemePreset).AccentLineBrush;
                DockedAccentLine.Width = 44;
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

        // 仅当目标尺寸真正改变时才启动动画，避免 500ms 轮询中途重复打断动画造成闪烁顿挫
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
        }
        else
        {
            // 主动收起后短暂冷却 450ms，避免鼠标尚未移出顶部时立刻又悬停弹开
            _hoverExpandTimer.Stop();
            _leaveCollapseTimer.Stop();
            _suppressHoverUntilUtc = DateTime.UtcNow.AddMilliseconds(450);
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
        return $"{safe / 60}:{safe % 60:D2}";
    }

    private void UpdateTabHighlight()
    {
        var palette = ThemeService.GetPalette(_settings.ThemePreset);
        var activeBg = new SolidColorBrush(palette.ActiveTabBg);
        var activeFg = new SolidColorBrush(palette.TextPrimary);
        var idleBg = Brushes.Transparent;
        var idleFg = new SolidColorBrush(palette.TextSecondary);

        void SetTab(System.Windows.Controls.Button btn, string key, UIElement panel)
        {
            bool active = _activeTab == key;
            btn.Background = active ? activeBg : idleBg;
            btn.Foreground = active ? activeFg : idleFg;
            panel.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }

        SetTab(TabMediaBtn, "media", MediaPanel);
        SetTab(TabClipBtn, "clip", ClipboardPanel);
        SetTab(TabShelfBtn, "shelf", ShelfPanel);
        SetTab(TabSysBtn, "system", SystemPanel);
        SetTab(TabNotesBtn, "notes", NotesPanel);
    }

    private void IslandBorder_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _leaveCollapseTimer.Stop();
        if (!_isExpanded && DateTime.UtcNow >= _suppressHoverUntilUtc)
        {
            _hoverExpandTimer.Start();
        }
    }

    private void IslandBorder_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hoverExpandTimer.Stop();
        if (_isExpanded && !_isDraggingOutFile && !IsUserTyping())
        {
            _leaveCollapseTimer.Start();
        }
    }

    private void IslandBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isExpanded)
        {
            _hoverExpandTimer.Stop();
            SetExpanded(true);
        }
    }

    // 顶部细条未展开时，直接滚动鼠标滚轮即可调节系统音量
    private void IslandBorder_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_isExpanded) return;
        e.Handled = true;
        _hoverExpandTimer.Stop();
        _suppressHoverUntilUtc = DateTime.UtcNow.AddMilliseconds(450);

        var current = _lastVolume ?? NativeInterop.ReadAudioStatus().VolumePercent;
        var step = e.Delta > 0 ? 4 : -4;
        var next = Math.Clamp(current + step, 0, 100);
        _lastVolume = next;
        _lastMuted = next == 0;
        NativeInterop.WriteSystemVolume(next);
        ShowHud(next == 0 ? "🔇" : "🔊", next, HudStyle.Volume);
    }

    // 右键菜单事件（精简版）
    private void MenuToggleExpand_Click(object sender, RoutedEventArgs e) => SetExpanded(!_isExpanded);
    private void MenuOpenSettings_Click(object sender, RoutedEventArgs e) { e.Handled = true; OpenSettingsWindow(); }
    private void MenuCheckUpdate_Click(object sender, RoutedEventArgs e) => _ = CheckUpdateAsync();
    private void MenuHide_Click(object sender, RoutedEventArgs e) => Hide();
    private void MenuExit_Click(object sender, RoutedEventArgs e) => ShutdownApp();

    private void CollapseBtn_Click(object sender, RoutedEventArgs e) { e.Handled = true; SetExpanded(false); }

    private void TabMediaBtn_Click(object sender, RoutedEventArgs e) => SwitchToTab("media");
    private void TabClipBtn_Click(object sender, RoutedEventArgs e) => SwitchToTab("clip");
    private void TabShelfBtn_Click(object sender, RoutedEventArgs e) => SwitchToTab("shelf");
    private void TabSysBtn_Click(object sender, RoutedEventArgs e) => SwitchToTab("system");
    private void TabNotesBtn_Click(object sender, RoutedEventArgs e) => SwitchToTab("notes");

    // 媒体控制
    private async void PrevBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.SendCommandAsync("previous");
    private async void PlayPauseBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.SendCommandAsync("play_pause");
    private async void NextBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.SendCommandAsync("next");

    private async void MediaProgressTrack_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_media.DurationSeconds <= 0 || MediaProgressTrack.ActualWidth <= 0) return;
        var pos = e.GetPosition(MediaProgressTrack);
        var ratio = Math.Clamp(pos.X / MediaProgressTrack.ActualWidth, 0, 1);
        var targetSecs = ratio * _media.DurationSeconds;
        await _mediaService.SeekAsync(targetSecs);
        MediaPosText.Text = FormatDuration(targetSecs);
        MediaProgressFill.Width = Math.Round(ratio * MediaProgressTrack.ActualWidth);
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVolumeSlider || !IsLoaded) return;
        var v = (int)Math.Round(e.NewValue);
        VolValueText.Text = $"{v}%";
        VolIconText.Text = v == 0 ? "🔇" : "🔊";
        NativeInterop.WriteSystemVolume(v);
    }

    // 快捷启动器
    private void AddQuickAppBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择要添加到 Pillux 快捷启动的程序",
            Filter = "应用程序与快捷方式 (*.exe;*.lnk)|*.exe;*.lnk|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            var name = Path.GetFileNameWithoutExtension(dlg.FileName);
            var item = new QuickAppItem
            {
                Name = name,
                ExecutablePath = dlg.FileName,
                IconGlyph = "🚀",
                AppIcon = QuickLaunchService.ExtractIcon(dlg.FileName)
            };
            _quickApps.Add(item);
            QuickLaunchService.Save(_quickApps);
        }
    }

    private void QuickAppCard_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string id })
        {
            var app = _quickApps.FirstOrDefault(x => x.Id == id);
            if (app == null) return;
            var exePath = app.ExecutablePath;
            SetExpanded(false);
            _ = Task.Run(() =>
            {
                try { Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true }); }
                catch { }
            });
        }
    }

    private void QuickAppCard_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string id })
        {
            var app = _quickApps.FirstOrDefault(x => x.Id == id);
            if (app != null)
            {
                _quickApps.Remove(app);
                QuickLaunchService.Save(_quickApps);
            }
        }
    }

    // 剪贴板交互（搜索 + 复写 + 离线 OCR + 置顶）
    private void ClipSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyClipboardFilter();

    private void ClipRow_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string id })
        {
            var entry = _allClipboardItems.FirstOrDefault(x => x.Id == id);
            if (entry == null) return;
            try
            {
                if (!string.IsNullOrEmpty(entry.ImagePath) && File.Exists(entry.ImagePath))
                {
                    var fullImg = ClipboardHistoryService.LoadFullImage(entry.ImagePath);
                    if (fullImg != null) Clipboard.SetImage(fullImg);
                }
                else if (!string.IsNullOrEmpty(entry.Content))
                {
                    Clipboard.SetText(entry.Content);
                }
                SetExpanded(false);
                if (_settings.ShowCopyToast)
                {
                    ShowToast("✓", "已复制", string.Empty, isAccentBlue: false, durationSeconds: 1.3);
                }
            }
            catch { }
        }
    }

    private async void OcrClipItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string id })
        {
            var entry = _allClipboardItems.FirstOrDefault(x => x.Id == id);
            if (entry?.ImagePath == null) return;
            await RunOcrAndCopyAsync(entry.ImagePath);
        }
    }

    private async void OcrShelfItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string path })
        {
            await RunOcrAndCopyAsync(path);
        }
    }

    private async Task RunOcrAndCopyAsync(string imagePath)
    {
        SetExpanded(false);
        ShowToast("🔍", "正在识字", "离线 OCR...", isAccentBlue: true, durationSeconds: 3.0);
        var text = await OcrService.RecognizeImageFileAsync(imagePath);
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowToast("!", "未识别到文字", string.Empty, isAccentBlue: true, durationSeconds: 1.8);
            return;
        }
        try
        {
            Clipboard.SetText(text);
            ShowToast("✓", "识字已复制", string.Empty, isAccentBlue: false, durationSeconds: 1.6);
        }
        catch { }
    }

    private void PinClipItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string id })
        {
            var entry = _allClipboardItems.FirstOrDefault(x => x.Id == id);
            if (entry == null) return;
            entry.IsPinned = !entry.IsPinned;
            SortAndSaveClipboard();
        }
    }

    private void RemoveClipItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string id })
        {
            var found = _allClipboardItems.FirstOrDefault(x => x.Id == id);
            if (found != null)
            {
                ClipboardHistoryService.DeleteImageFile(found.ImagePath);
                _allClipboardItems.Remove(found);
                SortAndSaveClipboard();
            }
        }
    }

    private void ClearClipBtn_Click(object sender, RoutedEventArgs e)
    {
        var unpinned = _allClipboardItems.Where(x => !x.IsPinned).ToList();
        foreach (var item in unpinned)
        {
            ClipboardHistoryService.DeleteImageFile(item.ImagePath);
            _allClipboardItems.Remove(item);
        }
        SortAndSaveClipboard();
    }

    private void RefreshClipboardVisibility()
    {
        var hasItems = _filteredClipboardItems.Count > 0;
        ClipEmptyHint.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
        ClipScroll.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
        TabClipBtn.Content = _allClipboardItems.Count > 0 ? $"📋 剪贴板 ({_allClipboardItems.Count})" : "📋 剪贴板";
    }

    // 系统洞察
    private void RefreshInsightsBtn_Click(object sender, RoutedEventArgs e) => _ = RefreshSystemInsightsAsync();

    private void KillProcessBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string name })
        {
            SystemInsightsService.KillProcessesByName(name);
            _ = RefreshSystemInsightsAsync();
        }
    }

    // 快捷便签
    private void DraftBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string idxStr } && int.TryParse(idxStr, out var idx))
        {
            SelectDraft(idx);
        }
    }

    private void NoteEditorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingDraft) return;
        _noteDrafts[_activeDraftIndex] = NoteEditorBox.Text ?? string.Empty;
        NotesService.SaveDrafts(_noteDrafts);
    }

    private void CopyNoteBtn_Click(object sender, RoutedEventArgs e)
    {
        var text = NoteEditorBox.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            Clipboard.SetText(text);
            SetExpanded(false);
            if (_settings.ShowCopyToast) ShowToast("✓", "已复制", string.Empty, isAccentBlue: false, durationSeconds: 1.3);
        }
        catch { }
    }

    private void ClearNoteBtn_Click(object sender, RoutedEventArgs e)
    {
        NoteEditorBox.Text = string.Empty;
    }

    // 底部快捷工具：一键截图、屏幕吸管取色、麦克风静音
    private void ScreenshotBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        SetExpanded(false);
        _ = Task.Run(() =>
        {
            try { Process.Start(new ProcessStartInfo("ms-screenclip:") { UseShellExecute = true }); }
            catch { }
        });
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
                if (_settings.ShowCopyToast)
                {
                    ShowToast("✓", "已复制", string.Empty, isAccentBlue: false, durationSeconds: 1.3);
                }
            }
            catch { }
        });
        picker.Show();
        picker.Activate();
    }

    private void MicMuteBtn_Click(object sender, RoutedEventArgs e)
    {
        var next = NativeInterop.ToggleMicMute();
        if (next.HasValue)
        {
            _micMuted = next.Value;
            UpdateMicButtonUi();
        }
    }

    private void UpdateMicButtonUi()
    {
        var palette = ThemeService.GetPalette(_settings.ThemePreset);
        if (_micMuted)
        {
            MicMuteBtn.Content = "🔇 麦已静音";
            MicMuteBtn.Background = palette.IsLight ? FrozenMicMutedLightBg : FrozenMicMutedDarkBg;
            MicMuteBtn.Foreground = palette.IsLight ? FrozenMicMutedLightFg : FrozenMicMutedDarkFg;
        }
        else
        {
            MicMuteBtn.Content = "🎤 麦克风";
            MicMuteBtn.SetResourceReference(BackgroundProperty, "ThemeControlBgBrush");
            MicMuteBtn.SetResourceReference(ForegroundProperty, "ThemeTextPrimaryBrush");
        }
    }

    private static string FormatSpeed(double bytesPerSec)
    {
        if (bytesPerSec < 1024) return $"{bytesPerSec:F0} B/s";
        if (bytesPerSec < 1024 * 1024) return $"{bytesPerSec / 1024.0:F0} KB/s";
        return $"{bytesPerSec / (1024.0 * 1024.0):F1} MB/s";
    }

    // 文件中转站（拖入 + 拖出 + 一键 ZIP）
    private void Window_DragEnter(object sender, System.Windows.DragEventArgs e)
    {
        if (_isDraggingOutFile) return;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        _leaveCollapseTimer.Stop();
        SwitchToTab("shelf");
        SetExpanded(true);
        DropZoneBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(167, 139, 250));
    }

    private void Window_DragLeave(object sender, System.Windows.DragEventArgs e)
    {
        DropZoneBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
    }

    private void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        DropZoneBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
        if (_isDraggingOutFile) return;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

        foreach (var path in paths) AddPathToShelf(path);
    }

    private void AddPathToShelf(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (_shelfItems.Any(i => string.Equals(i.FilePath, path, StringComparison.OrdinalIgnoreCase)))
            return;

        var name = Path.GetFileName(path);
        var ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        if (string.IsNullOrEmpty(ext)) ext = Directory.Exists(path) ? "DIR" : "FILE";

        var sizeText = File.Exists(path) ? FormatSize(new FileInfo(path).Length) : "文件夹";
        var (bg, fg) = PickBadgePalette(ext);

        _shelfItems.Insert(0, new ShelfItem
        {
            FilePath = path,
            FileName = name,
            Extension = ext.Length > 4 ? ext[..4] : ext,
            SizeText = sizeText,
            BadgeBackground = bg,
            BadgeForeground = fg
        });
        RefreshShelfVisibility();
    }

    private void PackZipBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_shelfItems.Count == 0) return;
        var zipPath = DownloadsWatcherService.PackFilesToZip(_shelfItems.Select(x => x.FilePath));
        if (!string.IsNullOrEmpty(zipPath))
        {
            AddPathToShelf(zipPath);
            ShowToast("📦", "已打包 ZIP", Path.GetFileName(zipPath), isAccentBlue: false, durationSeconds: 2.2);
        }
    }

    private void ShelfCard_MouseDown(object sender, MouseButtonEventArgs e) => _dragStartPoint = e.GetPosition(null);

    private void ShelfCard_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _isDraggingOutFile) return;
        var diff = _dragStartPoint - e.GetPosition(null);
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        if (sender is FrameworkElement { Tag: string path } && (File.Exists(path) || Directory.Exists(path)))
        {
            try
            {
                _isDraggingOutFile = true;
                var data = new DataObject(DataFormats.FileDrop, new[] { path });
                DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy);
            }
            catch { }
            finally { _isDraggingOutFile = false; }
        }
    }

    private void ShelfCard_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_isDraggingOutFile) return;
        if (sender is FrameworkElement { Tag: string path } && !string.IsNullOrWhiteSpace(path))
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch { }
        }
    }

    private void RemoveShelfItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string id })
        {
            var found = _shelfItems.FirstOrDefault(x => x.Id == id);
            if (found != null) _shelfItems.Remove(found);
            RefreshShelfVisibility();
        }
    }

    private void ClearShelfBtn_Click(object sender, RoutedEventArgs e)
    {
        _shelfItems.Clear();
        RefreshShelfVisibility();
    }

    private void RefreshShelfVisibility()
    {
        var hasItems = _shelfItems.Count > 0;
        ShelfEmptyHint.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
        ShelfScroll.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
        TabShelfBtn.Content = hasItems ? $"📁 中转站 ({_shelfItems.Count})" : "📁 中转站";
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F1} MB";
    }

    private static (SolidColorBrush Bg, SolidColorBrush Fg) PickBadgePalette(string ext) => ext switch
    {
        "PDF" => (new SolidColorBrush(Color.FromArgb(65, 244, 63, 94)), new SolidColorBrush(Color.FromRgb(253, 164, 175))),
        "PNG" or "JPG" or "JPEG" or "WEBP" or "SVG" => (new SolidColorBrush(Color.FromArgb(65, 14, 165, 233)), new SolidColorBrush(Color.FromRgb(125, 211, 252))),
        "ZIP" or "RAR" or "7Z" => (new SolidColorBrush(Color.FromArgb(65, 245, 158, 11)), new SolidColorBrush(Color.FromRgb(252, 211, 77))),
        _ => (new SolidColorBrush(Color.FromArgb(65, 16, 185, 129)), new SolidColorBrush(Color.FromRgb(110, 231, 183)))
    };

    private void ShutdownApp()
    {
        CleanupNative();
        System.Windows.Application.Current.Shutdown();
    }

    private void CleanupNative()
    {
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
