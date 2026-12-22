using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using Forms = System.Windows.Forms;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace DynamicIsland;

/// <summary>
/// 轻量全屏屏幕吸管取色器：启动时一次性截屏缓存，零 GDI 抖动实时预览像素颜色（#HEX + RGB），
/// 贴近屏幕边缘自动翻转预览卡片防止裁切；左键确认复制，右键或 Esc 取消。
/// </summary>
public sealed class ColorPickerOverlayWindow : Window
{
    private readonly Action<string> _onPicked;
    private readonly Border _previewPill;
    private readonly Border _swatch;
    private readonly TextBlock _hexText;
    private readonly TextBlock _rgbText;
    private readonly Canvas _canvas;
    private readonly Bitmap? _screenSnapshot;
    private readonly int _snapshotLeft;
    private readonly int _snapshotTop;
    private string _currentHex = "#FFFFFF";

    public ColorPickerOverlayWindow(Action<string> onPicked)
    {
        _onPicked = onPicked;

        // 预先截取虚拟桌面快照，避免 MouseMove 高频分配 GDI Bitmap
        var vs = Forms.SystemInformation.VirtualScreen;
        _snapshotLeft = vs.Left;
        _snapshotTop = vs.Top;
        try
        {
            if (vs.Width > 0 && vs.Height > 0)
            {
                _screenSnapshot = new Bitmap(vs.Width, vs.Height);
                using var g = Graphics.FromImage(_screenSnapshot);
                g.CopyFromScreen(vs.Left, vs.Top, 0, 0, new System.Drawing.Size(vs.Width, vs.Height));
            }
        }
        catch
        {
            _screenSnapshot?.Dispose();
            _screenSnapshot = null;
        }

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Cursor = Cursors.Cross;

        // 覆盖全部虚拟屏幕（支持多显示器）
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        _swatch = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1.5),
            BorderBrush = Brushes.White,
            Margin = new Thickness(0, 0, 8, 0)
        };

        _hexText = new TextBlock
        {
            Text = "#FFFFFF",
            Foreground = Brushes.White,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };

        _rgbText = new TextBlock
        {
            Text = "RGB(255,255,255)",
            Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)),
            FontSize = 10,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };

        var stack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        stack.Children.Add(_swatch);
        stack.Children.Add(_hexText);
        stack.Children.Add(_rgbText);

        _previewPill = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(232, 22, 22, 26)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(95, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10, 6, 12, 6),
            Child = stack,
            IsHitTestVisible = false
        };

        _canvas = new Canvas { Background = Brushes.Transparent };
        _canvas.Children.Add(_previewPill);
        Content = _canvas;

        MouseMove += OnOverlayMouseMove;
        MouseLeftButtonDown += OnOverlayLeftDown;
        MouseRightButtonDown += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (_, _) => _screenSnapshot?.Dispose();
    }

    private void OnOverlayMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var screenPt = Forms.Control.MousePosition;
        var color = SamplePixel(screenPt.X, screenPt.Y);
        _currentHex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        _hexText.Text = _currentHex;
        _rgbText.Text = $"RGB({color.R},{color.G},{color.B})";
        _swatch.Background = Services.ThemeService.MakeFrozen(Color.FromRgb(color.R, color.G, color.B));

        var localPt = e.GetPosition(_canvas);
        double pillW = _previewPill.ActualWidth > 0 ? _previewPill.ActualWidth : 196;
        double pillH = _previewPill.ActualHeight > 0 ? _previewPill.ActualHeight : 34;

        double left = localPt.X + 18;
        double top = localPt.Y + 18;
        if (left + pillW + 8 > _canvas.ActualWidth && _canvas.ActualWidth > 0)
            left = localPt.X - pillW - 14;
        if (top + pillH + 8 > _canvas.ActualHeight && _canvas.ActualHeight > 0)
            top = localPt.Y - pillH - 14;

        Canvas.SetLeft(_previewPill, Math.Max(4, left));
        Canvas.SetTop(_previewPill, Math.Max(4, top));
    }

    private void OnOverlayLeftDown(object sender, MouseButtonEventArgs e)
    {
        var picked = _currentHex;
        Close();
        _onPicked(picked);
    }

    private System.Drawing.Color SamplePixel(int x, int y)
    {
        try
        {
            if (_screenSnapshot != null)
            {
                int px = x - _snapshotLeft;
                int py = y - _snapshotTop;
                if (px >= 0 && px < _screenSnapshot.Width && py >= 0 && py < _screenSnapshot.Height)
                {
                    return _screenSnapshot.GetPixel(px, py);
                }
            }

            using var bmp = new Bitmap(1, 1);
            using var g = Graphics.FromImage(bmp);
            g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(1, 1));
            return bmp.GetPixel(0, 0);
        }
        catch
        {
            return System.Drawing.Color.White;
        }
    }
}
