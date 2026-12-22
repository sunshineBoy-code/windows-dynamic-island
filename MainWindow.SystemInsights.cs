using System.Windows;
using System.Windows.Media;
using DynamicIsland.Services;
using MessageBox = System.Windows.MessageBox;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace DynamicIsland;

public partial class MainWindow
{
    private async Task RefreshSystemInsightsAsync()
    {
        var (memList, portList) = await Task.Run(() =>
            (SystemInsightsService.GetTopMemoryProcesses(10, _lastTotalMemoryGb), SystemInsightsService.GetListeningTcpPorts(14)));

        _memRanking.Clear();
        foreach (var m in memList) _memRanking.Add(m);

        _tcpPorts.Clear();
        foreach (var p in portList) _tcpPorts.Add(p);
    }

    private void PushCpuSparklineSample(int cpuPercent)
    {
        _cpuHistory.Enqueue(Math.Clamp(cpuPercent, 0, 100));
        while (_cpuHistory.Count > 24) _cpuHistory.Dequeue();

        var pts = new PointCollection(_cpuHistory.Count);
        const double w = 186.0;
        const double h = 18.0;
        int i = 0;
        int n = Math.Max(1, _cpuHistory.Count - 1);
        foreach (var v in _cpuHistory)
        {
            double x = (_cpuHistory.Count == 1) ? w : (i / (double)n) * w;
            double y = h - (v / 100.0) * (h - 2) - 1;
            pts.Add(new Point(x, y));
            i++;
        }
        pts.Freeze();
        CpuSparkline.Points = pts;
    }

    private void UpdateMemoryRing(int percent, double usedGb, double totalGb)
    {
        MemRingPercentText.Text = $"{percent}%";
        MemUsedGbText.Text = $"{usedGb:F1} GB";
        MemTotalGbText.Text = $"总计 {totalGb:F1} GB";

        if (percent >= 90)
        {
            MemRingArc.Stroke = FrozenRingRed;
            MemPressureText.Text = "压力 较高";
        }
        else if (percent >= 75)
        {
            MemRingArc.Stroke = FrozenRingOrange;
            MemPressureText.Text = "压力 中等";
        }
        else
        {
            MemRingArc.Stroke = FrozenRingGreen;
            MemPressureText.Text = "压力 正常";
        }

        // 绘制精确圆弧 (72x72, 中心 36,36, 半径 32.5)
        double clamped = Math.Clamp(percent, 1, 99.9);
        double angleRad = (clamped / 100.0) * 2.0 * Math.PI - Math.PI / 2.0;
        const double cx = 36.0, cy = 36.0, r = 32.5;
        var startPt = new Point(cx, cy - r);
        var endPt = new Point(cx + r * Math.Cos(angleRad), cy + r * Math.Sin(angleRad));

        var fig = new PathFigure { StartPoint = startPt, IsClosed = false };
        fig.Segments.Add(new ArcSegment(endPt, new Size(r, r), 0, clamped > 50, SweepDirection.Clockwise, true));
        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        geo.Freeze();
        MemRingArc.Data = geo;
    }

    private void UpdateSysSubTabHighlight()
    {
        var palette = ThemeService.GetPalette(_settings.ThemePreset);
        var activeBg = ThemeService.MakeFrozen(palette.ActiveTabBg);
        var idleBg = ThemeService.MakeFrozen(palette.ControlBg);
        SubTabMemBtn.Background = _sysSubTab == "mem" ? activeBg : idleBg;
        SubTabPortBtn.Background = _sysSubTab == "port" ? activeBg : idleBg;
        MemRankingScroll.Visibility = _sysSubTab == "mem" ? Visibility.Visible : Visibility.Collapsed;
        TcpPortsScroll.Visibility = _sysSubTab == "port" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SubTabMemBtn_Click(object sender, RoutedEventArgs e) { _sysSubTab = "mem"; UpdateSysSubTabHighlight(); }
    private void SubTabPortBtn_Click(object sender, RoutedEventArgs e) { _sysSubTab = "port"; UpdateSysSubTabHighlight(); }
    private void RefreshInsightsBtn_Click(object sender, RoutedEventArgs e) => _ = RefreshSystemInsightsAsync();

    private async void CleanMemoryBtn_Click(object sender, RoutedEventArgs e)
    {
        int count = await Task.Run(NativeInterop.TrimSystemMemory);
        await RefreshSystemInsightsAsync();
        ShowToast("✨", "内存已清理", $"优化 {count} 个进程", isAccentBlue: false, durationSeconds: 2.0);
    }

    private void KillProcessBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string name } && !string.IsNullOrWhiteSpace(name))
        {
            var confirm = MessageBox.Show(
                $"确定要强制结束所有名为「{name}」的进程吗？\n未保存的工作可能会丢失。",
                "Pillux - 结束进程确认",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;

            SystemInsightsService.KillProcessesByName(name);
            _ = RefreshSystemInsightsAsync();
        }
    }
}
