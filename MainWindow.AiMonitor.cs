using System.Windows;
using System.Windows.Input;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    private async Task RefreshAiSessionsAsync()
    {
        var list = await Task.Run(AiMonitorService.ScanSessions);
        var prevSessionId = _selectedAiSession?.SessionId;

        _aiSessions.Clear();
        foreach (var s in list) _aiSessions.Add(s);

        int activeCount = _aiSessions.Count(x => x.IsActive);
        _hasActiveAiSession = activeCount > 0;
        NavAiDot.Visibility = _hasActiveAiSession ? Visibility.Visible : Visibility.Collapsed;
        AiActiveCountText.Text = activeCount > 0 ? $"{activeCount} 活跃" : $"共 {_aiSessions.Count} 个";

        var activeOne = _aiSessions.FirstOrDefault(x => x.IsActive);
        if (activeOne != null)
        {
            TopAiBannerProvider.Text = activeOne.Provider;
            TopAiBannerText.Text = activeOne.Title;
        }
        UpdateTopAiBannerVisibility();
        RefreshVisualState();

        var target = (!string.IsNullOrEmpty(prevSessionId)
            ? _aiSessions.FirstOrDefault(x => x.SessionId == prevSessionId)
            : null) ?? _aiSessions.FirstOrDefault();

        SelectAiSession(target);
    }

    private void SelectAiSession(AiSessionInfo? session)
    {
        _selectedAiSession = session;
        foreach (var item in _aiSessions)
            item.IsSelected = session != null && item.SessionId == session.SessionId;

        // 刷新底部会话胶囊的选中高亮样式
        AiSessionsControl.ItemsSource = null;
        AiSessionsControl.ItemsSource = _aiSessions;

        bool hasSession = session != null;
        AiEmptyLeftHint.Visibility = hasSession ? Visibility.Collapsed : Visibility.Visible;
        AiLeftDetailGrid.Visibility = hasSession ? Visibility.Visible : Visibility.Collapsed;

        if (session == null)
        {
            AiTopCachePill.Visibility = Visibility.Collapsed;
            AiChangedCountText.Text = "本轮改动 0";
            AiRecentFilesControl.ItemsSource = null;
            AiThinkingCard.Visibility = Visibility.Collapsed;
            AiStepsControl.ItemsSource = null;
            return;
        }

        AiStatusText.Text = session.StatusLabel;
        AiStatusText.Foreground = session.StatusDotBrush;
        AiSubtitleDot.Fill = session.StatusDotBrush;
        AiSubtitleText.Text = session.Subtitle;
        AiDetailElapsedText.Text = $"⏱ {session.ElapsedLabel}";
        AiDetailTitleText.Text = session.Title;

        if (!string.IsNullOrWhiteSpace(session.TokenCacheLabel))
        {
            AiTokenCacheBadge.Visibility = Visibility.Visible;
            AiTokenCacheText.Text = session.TokenCacheLabel;
            AiTopCachePill.Visibility = Visibility.Visible;
            AiTopCacheText.Text = session.TokenCacheLabel;
        }
        else
        {
            AiTokenCacheBadge.Visibility = Visibility.Collapsed;
            AiTopCachePill.Visibility = Visibility.Collapsed;
        }

        AiCurrentActionText.Text = session.CurrentActionLabel;

        // 任务进度条与步骤清单
        if (session.HasChecklist)
        {
            AiProgressRow.Visibility = Visibility.Visible;
            AiNoChecklistHint.Visibility = Visibility.Collapsed;
            AiChecklistScroll.Visibility = Visibility.Visible;
            AiProgressRatioText.Text = session.ProgressRatioText;
            var trackW = AiProgressTrack.ActualWidth > 10 ? AiProgressTrack.ActualWidth : 170.0;
            AiProgressFill.Width = Math.Round(session.ProgressFraction * trackW);
            AiChecklistControl.ItemsSource = session.Checklist;
        }
        else
        {
            AiProgressRow.Visibility = Visibility.Collapsed;
            AiChecklistScroll.Visibility = Visibility.Collapsed;
            AiNoChecklistHint.Visibility = Visibility.Visible;
            AiChecklistControl.ItemsSource = null;
        }

        // 右栏：本轮改动文件
        AiChangedCountText.Text = $"本轮改动 {session.ChangedFilesCount}";
        AiRecentFilesControl.ItemsSource = session.DisplayFiles;

        // 右栏：最新思考过程
        if (session.HasThinking)
        {
            AiThinkingCard.Visibility = Visibility.Visible;
            AiThinkingText.Text = session.LatestThinking;
            AiThinkingBodyScroll.Visibility = _isAiThinkingExpanded ? Visibility.Visible : Visibility.Collapsed;
            AiThinkingToggleText.Text = _isAiThinkingExpanded ? "收起 ⌄" : "展开 〉";
        }
        else
        {
            AiThinkingCard.Visibility = Visibility.Collapsed;
        }

        // 右栏：工具调用时间线
        AiStepsControl.ItemsSource = session.Steps;
    }

    private void UpdateTopAiBannerVisibility()
    {
        var hasActive = _aiSessions.Any(x => x.IsActive);
        TopAiBanner.Visibility = (hasActive && _activeTab != "ai") ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AiSessionCard_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: AiSessionInfo info }) SelectAiSession(info);
    }

    private void AiThinkingHeader_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _isAiThinkingExpanded = !_isAiThinkingExpanded;
        AiThinkingBodyScroll.Visibility = _isAiThinkingExpanded ? Visibility.Visible : Visibility.Collapsed;
        AiThinkingToggleText.Text = _isAiThinkingExpanded ? "收起 ⌄" : "展开 〉";
    }

    private void AiFullWidthBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _isAiFullWidth = !_isAiFullWidth;
        AiLeftCol.Width = _isAiFullWidth ? new GridLength(0) : new GridLength(232);
        AiGapCol.Width = _isAiFullWidth ? new GridLength(0) : new GridLength(10);
        AiLeftCard.Visibility = _isAiFullWidth ? Visibility.Collapsed : Visibility.Visible;
        AiFullWidthBtn.Content = _isAiFullWidth ? "◫ 分栏视图" : "◫ 全宽阅读";
        if (_isAiFullWidth)
        {
            AiFullWidthBtn.SetResourceReference(BackgroundProperty, "ThemeBadgeBgBrush");
            AiFullWidthBtn.SetResourceReference(ForegroundProperty, "ThemeBadgeTextBrush");
        }
        else
        {
            AiFullWidthBtn.SetResourceReference(BackgroundProperty, "ThemeControlBgBrush");
            AiFullWidthBtn.SetResourceReference(ForegroundProperty, "ThemeTextSecondaryBrush");
        }
    }

    private void RefreshAiBtn_Click(object sender, RoutedEventArgs e) => _ = RefreshAiSessionsAsync();

    private void FocusAiWindowBtn_Click(object sender, RoutedEventArgs e)
    {
        var proc = _selectedAiSession?.ProcessName ?? _aiSessions.FirstOrDefault()?.ProcessName;
        if (!string.IsNullOrEmpty(proc)) AiMonitorService.FocusProviderWindow(proc);
    }
}
