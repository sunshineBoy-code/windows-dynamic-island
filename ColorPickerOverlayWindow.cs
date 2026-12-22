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
/// 轻量全屏屏幕吸管取色器：移动光标实时预览像素颜色与 #HEX 值，左键确认复制，右键或 Esc 取消。
/// </summary>
public sealed class ColorPickerOverlayWindow : Window
{
    private readonly Action<string> _onPicked;
    private readonly Border _previewPill;
    private readonly Border _swatch;
    private readonly TextBlock _hexText;
    private readonly Canvas _canvas;
    private string _currentHex = "#FFFFFF";

    public ColorPickerOverlayWindow(Action<string> onPicked)
    {
        _onPicked = onPicked;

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
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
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

        var stack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        stack.Children.Add(_swatch);
        stack.Children.Add(_hexText);

        _previewPill = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(230, 24, 24, 28)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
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
    }

    private void OnOverlayMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var screenPt = Forms.Control.MousePosition;
        var color = SamplePixel(screenPt.X, screenPt.Y);
        _currentHex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        _hexText.Text = _currentHex;
        _swatch.Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));

        var localPt = e.GetPosition(_canvas);
        Canvas.SetLeft(_previewPill, localPt.X + 18);
        Canvas.SetTop(_previewPill, localPt.Y + 18);
    }

    private void OnOverlayLeftDown(object sender, MouseButtonEventArgs e)
    {
        var picked = _currentHex;
        Close();
        _onPicked(picked);
    }

    private static System.Drawing.Color SamplePixel(int x, int y)
    {
        try
        {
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
