using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using JSoundManager.Core;

namespace JSoundManager.UI;

/// <summary>
/// Esito di una scorciatoia: l'app, il suo cavo e dove arriva. Non prende il fuoco, non riceve clic e
/// sparisce da solo.
/// </summary>
public sealed class Feedback : Window
{
    private readonly Border _icon = new() { Width = 36, Height = 36 };
    private readonly Line _cable = new() { X2 = 32, Y1 = 4, Y2 = 4, StrokeThickness = 3, Width = 32, Height = 8, Margin = new(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Rectangle _plug = new() { Width = 14, Height = 8, RadiusX = 2, RadiusY = 2, Margin = new(-2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _output = new() { Width = 36, Height = 36, CornerRadius = new(8) };
    private readonly ContentControl _glyph = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _name = new() { Style = Ui.Style("Hint"), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _text = new() { FontSize = 15, FontWeight = FontWeights.Medium, LineHeight = 20, TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _timer = new();

    public Feedback()
    {
        Style = Ui.Style("AppWindow");
        (Title, WindowStyle, AllowsTransparency, Background) = (L.T("Esito della scorciatoia", "Shortcut result"), WindowStyle.None, true, Brushes.Transparent);
        (Topmost, ShowInTaskbar, ShowActivated, Focusable, IsHitTestVisible) = (true, false, false, false, false);
        (SizeToContent, ResizeMode, WindowStartupLocation) = (SizeToContent.WidthAndHeight, ResizeMode.NoResize, WindowStartupLocation.Manual);
        RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.HighQuality);
        _output.Child = _glyph;
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 320, Margin = new(16, 0, 0, 0) };
        texts.Children.Add(_name); texts.Children.Add(_text);
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var e in new UIElement[] { _icon, _cable, _plug, _output, texts }) line.Children.Add(e);
        Content = new Border { Background = Ui.Brush("Card"), BorderBrush = Ui.Brush("Pressed"), BorderThickness = new(1), CornerRadius = new(16), Padding = new(16, 12, 24, 12), Child = line };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x80 | 0x20); // NOACTIVATE, TOOLWINDOW, TRANSPARENT
        };
        SizeChanged += (_, _) => Place();
        _timer.Tick += (_, _) => Leave();
    }

    public void Show(AppEntry app, Notice n, OutputView? output)
    {
        (_icon.Child, _icon.Tag) = (null, null);
        AppRow.Icon(_icon, app);
        bool done = n.Kind == NoticeKind.Done, lit = done && (n.About == HotkeyAction.Output || app.Muted != true);
        _cable.Stroke = _plug.Fill = Ui.Brush(lit ? "Accent" : "Cable");
        _cable.StrokeDashArray = done ? null : [1.5, 1];
        _output.Background = Ui.Brush(lit ? "Accent" : "Raised");
        _glyph.Foreground = Ui.Brush(lit ? "AccentInk" : "Text");
        _glyph.Content = new Glyph(n.Kind == NoticeKind.Problem ? "Close" : n.About == HotkeyAction.Mute ? lit ? "Volume" : "Mute" : output is null ? "Speakers" : Ui.Shape(output.Kind));
        _name.Text = app.Name;
        _text.Text = n.Text;
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        if (!IsVisible) Show();
        Place();
        _timer.Stop();
        _timer.Interval = TimeSpan.FromSeconds(done ? 1.8 : 3.2);
        _timer.Start();
    }

    private void Leave()
    {
        _timer.Stop();
        if (!SystemParameters.ClientAreaAnimation) { Hide(); return; }
        var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
        a.Completed += (_, _) => { if (!_timer.IsEnabled) Hide(); };
        BeginAnimation(OpacityProperty, a);
    }

    /// <summary>In basso al centro del monitor su cui si sta lavorando.</summary>
    private void Place()
    {
        var h = new WindowInteropHelper(this).Handle;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (h == 0 || !GetMonitorInfo(MonitorFromWindow(GetForegroundWindow(), 1), ref info) || !GetWindowRect(h, out var r)) return;
        int x = (info.Work.Left + info.Work.Right - (r.Right - r.Left)) / 2, y = info.Work.Bottom - (r.Bottom - r.Top) - 48;
        SetWindowPos(h, -1, x, y, 0, 0, 0x1 | 0x10); // NOSIZE, NOACTIVATE
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, int flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect r);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, int flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint hwnd, int index, int value);
}
