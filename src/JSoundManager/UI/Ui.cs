using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using JSoundManager.Audio;
using JSoundManager.Core;

namespace JSoundManager.UI;

public static class Ui
{
    public static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
    public static Style Style(string key) => (Style)Application.Current.FindResource(key);

    public static string Shape(OutputKind kind) => kind switch
    {
        OutputKind.Headphones => "Headphones", OutputKind.Headset => "Headset", OutputKind.Display => "Display", _ => "Speakers",
    };

    /// <summary>Icona dell'uscita. Il numero distingue due monitor o due cuffie uguali, ed è lo stesso in tutta l'app.</summary>
    public static FrameworkElement OutputIcon(OutputView o)
    {
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Height = 18 };
        g.Children.Add(new Glyph(Shape(o.Kind)) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 0, o.Badge > 0 ? 8 : 0, 0) });
        if (o.Badge > 0) g.Children.Add(new TextBlock { Text = o.Badge.ToString(), FontSize = 11, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(19, 0, 0, -3) });
        return g;
    }

    /// <summary>Una combinazione come tasti: «Ctrl + Alt + S» diventa tre tasti.</summary>
    public static FrameworkElement Keycaps(string combination)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var key in combination.Split(" + "))
            line.Children.Add(new Border
            {
                Background = Brush("Pressed"), BorderBrush = Brush("Cable"), BorderThickness = new(1, 1, 1, 2), CornerRadius = new(4), Height = 24, MinWidth = 24, Padding = new(6, 0, 6, 0), Margin = new(0, 0, 4, 0),
                Child = new TextBlock { Text = key, FontSize = 12, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
        return line;
    }

    /// <summary>
    /// «DELL S2721 (NVIDIA High Definition Audio)» diventa «DELL S2721», «Cuffie (HyperX Cloud)» diventa «HyperX Cloud».
    /// Se due uscite si confondono vale l'altra parte, e in ultimo il nome intero.
    /// </summary>
    public static string Short(string? id, IEnumerable<OutputView> all)
    {
        var known = all.Where(o => o.Available || o.Id == id).ToList();
        if (known.Find(o => o.Id == id) is not { } output) return L.T("un'uscita sconosciuta", "an unknown output");
        return Parts(output).FirstOrDefault(part => known.Count(o => Parts(o).Contains(part)) == 1) ?? output.Name;

        // Di un monitor conta il modello, che sta prima della parentesi. Delle altre uscite il prodotto, che sta dentro.
        static string[] Parts(OutputView o)
        {
            int at = o.Name.IndexOf(" (", StringComparison.Ordinal);
            if (at <= 0 || !o.Name.EndsWith(')')) return [o.Name];
            string before = o.Name[..at], inside = Regex.Replace(o.Name[(at + 2)..^1], @"^\d+- ", "");
            return o.Kind == OutputKind.Display ? [before, inside] : [inside, before];
        }
    }
}

/// <summary>Disegno a tratto del tema, del colore del testo che lo circonda.</summary>
public sealed class Glyph : FrameworkElement
{
    public string Shape { get; set; } = "";
    public Glyph() => (Width, Height, VerticalAlignment) = (18, 18, VerticalAlignment.Center);
    public Glyph(string shape) : this() => Shape = shape;

    protected override void OnRender(DrawingContext dc)
    {
        double scale = Width / 24;
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(null, new(TextElement.GetForeground(this), 1.5 / scale) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round },
            (Geometry)Application.Current.FindResource(Shape));
    }
}

/// <summary>Passaggi brevi, solo in risposta all'utente. Seguono «Effetti di animazione» di Windows.</summary>
public static class Motion
{
    public static readonly IEasingFunction Out = new QuarticEase { EasingMode = EasingMode.EaseOut };

    private static DependencyProperty Eased(string name, Action<FrameworkElement, double, bool> apply) => DependencyProperty.RegisterAttached(name, typeof(double), typeof(Motion),
        new(double.NaN, (o, e) => { if (o is FrameworkElement f && e.NewValue is double v && !double.IsNaN(v)) apply(f, v, e.OldValue is double old && !double.IsNaN(old) && f.IsLoaded && f.IsVisible && SystemParameters.ClientAreaAnimation); }));

    private static void Set(IAnimatable o, DependencyProperty p, double value, int ms, bool animate)
    {
        o.BeginAnimation(p, animate ? new DoubleAnimation(value, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Out } : null);
        if (!animate) ((DependencyObject)o).SetValue(p, value);
    }

    /// <summary>Spostamento orizzontale: il pomello degli interruttori.</summary>
    public static readonly DependencyProperty ShiftProperty = Eased("Shift", (e, v, move) =>
    {
        if (e.RenderTransform is not TranslateTransform { IsFrozen: false } t) e.RenderTransform = t = new();
        Set(t, TranslateTransform.XProperty, v, 160, move);
    });
    public static double GetShift(DependencyObject o) => (double)o.GetValue(ShiftProperty);
    public static void SetShift(DependencyObject o, double value) => o.SetValue(ShiftProperty, value);
}

/// <summary>Icone originali, lette dal file dell'app e mai dal processo.</summary>
public static class AppIcons
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? For(string path)
    {
        if (Cache.TryGetValue(path, out var known)) return known;
        ImageSource? image = null;
        if (File.Exists(path) && SHDefExtractIcon(path, 0, 0, out var icon, 0, 64) == 0 && icon != 0)
            try
            {
                image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
            }
            finally { DestroyIcon(icon); }
        image ??= StoreLogo(path);
        if (image is not null) Cache[path] = image; // un file assente può tornare: si riprova
        return image;
    }

    /// <summary>Molte app dello Store non hanno un'icona nell'eseguibile: si usa il logo del pacchetto.</summary>
    private static ImageSource? StoreLogo(string path)
    {
        try
        {
            for (var dir = Path.GetDirectoryName(path); dir is not null && dir.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase); dir = Path.GetDirectoryName(dir))
            {
                var manifest = Path.Combine(dir, "AppxManifest.xml");
                if (!File.Exists(manifest)) continue;
                var logo = XDocument.Load(manifest).Descendants().Attributes("Square44x44Logo").FirstOrDefault()?.Value;
                if (logo is null) return null;
                var full = Path.Combine(dir, logo);
                var file = Directory.EnumerateFiles(Path.GetDirectoryName(full)!, Path.GetFileNameWithoutExtension(full) + "*.png")
                    .Where(f => !f.Contains("contrast", StringComparison.OrdinalIgnoreCase)).MaxBy(f => new FileInfo(f).Length);
                if (file is null) return null;
                var image = new BitmapImage();
                image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.DecodePixelWidth = 64; image.UriSource = new(file); image.EndInit();
                image.Freeze();
                return image;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or NotSupportedException) { }
        return null;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHDefExtractIconW")] private static extern int SHDefExtractIcon(string file, int index, uint flags, out nint large, nint small, uint size);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
}
