using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using JSoundManager.Core;

namespace JSoundManager.UI;

public enum DeskMode { Rack, Line, Stack }

/// <summary>
/// Misure comuni a tutte le righe. Con spazio: righe a sinistra, uscite a destra e cavi in mezzo (Rack). Con meno spazio le
/// uscite restano solo nelle righe (Line), che infine si dispongono su tre livelli (Stack).
/// </summary>
public readonly record struct Desk(DeskMode Mode, double Width, double Name, double Slider, int PerLine, int Count)
{
    public const double RackWidth = 288, RowHeight = 72, Cell = 32, Icon = 36;
    private const double Fixed = 224, MinName = 148, MinSlider = 104, MinCable = 88;

    public static double Margin(DeskMode mode) => mode == DeskMode.Stack ? 16 : 24;
    public double Pad => Margin(Mode);
    public int Lines => Mode == DeskMode.Stack ? Math.Max(1, (Count + PerLine - 1) / PerLine) : 1;
    public double Height => Mode == DeskMode.Stack ? 108 + Lines * Cell + 4 + 16 : RowHeight;
    public double StripWidth => Math.Min(Count, PerLine) * Cell + 4;

    /// <param name="width">Larghezza della finestra.</param>
    public static Desk For(double width, int count)
    {
        double strip = count * Cell + 4, free = width - Fixed - strip;
        double rack = free - RackWidth - MinName - MinSlider - MinCable;
        if (rack >= 0 && count > 0) return new(DeskMode.Rack, width - RackWidth, Math.Round(MinName + Math.Min(rack * 0.4, 132)), Math.Round(MinSlider + Math.Min(rack * 0.3, 136)), count, count);
        double line = free - 24 - MinName - MinSlider;
        if (line >= 0) return new(DeskMode.Line, width, Math.Round(MinName + line * 0.5), Math.Round(MinSlider + line * 0.5), Math.Max(1, count), count);
        double inner = width - 32;
        return new(DeskMode.Stack, width, inner - Icon - 12 - 40, inner - 80, Math.Max(1, (int)((inner - 4) / Cell)), count);
    }
}

/// <summary>Le uscite, una volta sola e con il nome per esteso: è qui che entrano i cavi.</summary>
public sealed class Rack : StackPanel
{
    private readonly Dictionary<string, Border> _cards = [];
    private string _shown = "";
    private string? _pointed;
    private Dictionary<string, int> _plugs = [];

    /// <summary>Distanza fra due spinotti nella stessa uscita.</summary>
    public const double PlugStep = 12;

    public void Update(IReadOnlyList<OutputView> outputs, IReadOnlyList<OutputView> all)
    {
        var signature = string.Join("\n", outputs) + all.Count(o => o.Available);
        if (signature == _shown) return;
        _shown = signature;
        Children.Clear();
        _cards.Clear();
        foreach (var o in outputs)
        {
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock { Text = Ui.Short(o.Id, all), FontWeight = FontWeights.Medium, LineHeight = 18, MaxHeight = 36, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis });
            if (o.IsDefault) texts.Children.Add(new TextBlock { Text = L.T("Predefinita di Windows", "Windows default"), FontSize = 12, LineHeight = 16, Foreground = Ui.Brush("Muted") });
            var icon = Ui.OutputIcon(o);
            icon.Margin = new(0, 0, o.Badge > 0 ? 12 : 20, 0);
            TextElement.SetForeground(icon, Ui.Brush("Secondary"));
            var line = new DockPanel();
            line.Children.Add(icon); line.Children.Add(texts);
            var card = new Border { Height = 64, Margin = new(0, 0, 0, 8), Padding = new(20, 0, 12, 0), CornerRadius = new(10), BorderThickness = new(1), BorderBrush = Ui.Brush("Hairline"), Background = Ui.Brush("Raised"), Child = line, ToolTip = o.Name };
            _cards[o.Id] = card;
            Children.Add(card);
        }
        Point(_pointed);
        Fit(_plugs);
    }

    /// <summary>Un'uscita cresce con i cavi che riceve, così gli spinotti non si sovrappongono.</summary>
    public void Fit(Dictionary<string, int> plugs)
    {
        _plugs = plugs;
        foreach (var (id, card) in _cards) card.Height = Math.Max(64, plugs.GetValueOrDefault(id) * PlugStep + 16);
    }

    public FrameworkElement? Card(string? id) => id is not null && _cards.TryGetValue(id, out var c) ? c : null;

    /// <summary>Mostra a quale uscita corrisponde l'icona sotto il puntatore.</summary>
    public void Point(string? id)
    {
        _pointed = id;
        foreach (var (key, card) in _cards) card.BorderBrush = Ui.Brush(key == id ? "Secondary" : "Hairline");
    }
}

/// <summary>
/// Un cavo per app, dalla riga all'uscita. Acceso = si sente. Grigio = muto o silenzio. Tratteggiato = destinazione che
/// l'audio non ha ancora raggiunto.
/// </summary>
public sealed class Cables : FrameworkElement
{
    private readonly record struct Cable(AppRow Row, Point From, Point To, bool Lit, bool Dashed);

    private List<Cable> _cables = [];
    private Panel? _rows;
    private Rack? _rack;
    private (AppRow Row, string Output)? _pointed;
    private AppRow? _traced;

    /// <summary>Quanto si attenuano i cavi delle altre righe, da 0 a 1.</summary>
    private static readonly DependencyProperty DimProperty = DependencyProperty.Register("Dim", typeof(double), typeof(Cables), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public Cables() => (IsHitTestVisible, ClipToBounds) = (false, true);

    public void Attach(Panel rows, Rack rack)
    {
        (_rows, _rack) = (rows, rack);
        LayoutUpdated += (_, _) => Trace(); // scorrimento, ridimensionamento e note cambiano la posizione delle righe
    }

    public void Point(AppRow row, string? output) { _pointed = output is null ? null : (row, output); _rack?.Point(output); Trace(); }

    /// <summary>Mette in evidenza il cavo di una riga; null li riporta tutti uguali.</summary>
    public void Follow(AppRow? row)
    {
        if (row is not null && row != _traced) { _traced = row; InvalidateVisual(); }
        double dim = row is null ? 0 : 1;
        if (SystemParameters.ClientAreaAnimation) BeginAnimation(DimProperty, new DoubleAnimation(dim, TimeSpan.FromMilliseconds(160)) { EasingFunction = Motion.Out });
        else SetValue(DimProperty, dim);
    }

    public void Trace()
    {
        if (_rows is null || _rack is null || !IsVisible) return;
        var rows = _rows.Children.OfType<AppRow>().Where(r => r.HasCable).ToList();
        // Più cavi nella stessa uscita entrano uno sotto l'altro, nell'ordine delle righe.
        var ends = rows.SelectMany(r => r.Ends.Select(e => (Row: r, e.Output, e.Dashed))).Where(e => _rack.Card(e.Output) is not null).ToList();
        var counts = ends.GroupBy(e => e.Output).ToDictionary(g => g.Key, g => g.Count());
        _rack.Fit(counts);
        var used = new Dictionary<string, int>();
        List<Cable> next = [];
        foreach (var (row, output, dashed) in ends)
        {
            int n = counts[output], k = used[output] = used.GetValueOrDefault(output) + 1;
            double y = End(output).Y + (k - (n + 1) / 2.0) * Rack.PlugStep;
            if (!dashed && row.Main == output) y = row.Glide(output, y);
            next.Add(new(row, row.TranslatePoint(row.Socket, this), new(End(output).X, y), row.Lit && !dashed, dashed));
        }
        if (_pointed is { } p && p.Row.HasCable && _rack.Card(p.Output) is not null && !p.Row.Ends.Any(e => e.Output == p.Output)) next.Add(new(p.Row, p.Row.TranslatePoint(p.Row.Socket, this), End(p.Output), false, true));
        if (next.SequenceEqual(_cables)) return;
        _cables = next;
        InvalidateVisual();

        Point End(string id) { var card = _rack.Card(id)!; return card.TranslatePoint(new(0, card.ActualHeight / 2), this); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        bool following = _cables.Exists(c => c.Row == _traced); // un'app chiusa o tolta non ha un cavo da seguire
        double others = following ? 1 - 0.8 * (double)GetValue(DimProperty) : 1;
        foreach (var c in _cables.OrderBy(c => following && others < 1 && c.Row == _traced).ThenBy(c => c.Lit))
        {
            dc.PushOpacity(c.Row == _traced ? 1 : others);
            Draw(dc, c);
            dc.Pop();
        }
    }

    private static void Draw(DrawingContext dc, Cable c)
    {
        var color = Ui.Brush(c.Lit ? "Accent" : "Cable");
        double plug = c.To.X - 16, bend = Math.Max(32, (plug - c.From.X) * 0.5);
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(c.From, false, false);
            x.BezierTo(new(c.From.X + bend, c.From.Y), new(plug - bend, c.To.Y), new(plug, c.To.Y), true, true);
        }
        g.Freeze();
        if (c.Dashed) { dc.DrawGeometry(null, new(Ui.Brush("Secondary"), 1.5) { DashStyle = new([3, 3], 0), DashCap = PenLineCap.Flat }, g); return; }
        dc.DrawGeometry(null, new(Ui.Brush("Page"), 7), g); // stacca un cavo da quello che gli passa sotto
        dc.DrawGeometry(null, new(color, 3) { StartLineCap = PenLineCap.Round }, g);
        // Spinotto: corpo, anello e punta che entra nell'uscita.
        double y = Math.Round(c.To.Y);
        dc.DrawRoundedRectangle(color, null, new(plug - 2, y - 4, 14, 8), 2, 2);
        dc.DrawRectangle(color, null, new(plug + 13, y - 2, 2, 4));
        dc.DrawRoundedRectangle(color, null, new(plug + 16, y - 2, 8, 4), 2, 2);
    }
}

public enum OutputMark { None, InUse, Next, Switching, Waiting }

/// <summary>Un'uscita nella riga di un'app. Solo «InUse», letto dalle sessioni reali, la accende.</summary>
public sealed class OutputButton : Button
{
    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(nameof(Mark), typeof(OutputMark), typeof(OutputButton), new(OutputMark.None));
    public OutputMark Mark { get => (OutputMark)GetValue(MarkProperty); set => SetValue(MarkProperty, value); }
    public string DeviceId { get; init; } = "";
    public OutputButton() => Style = Ui.Style("Output");

    public void Describe(AppView v, OutputView o)
    {
        (Mark, var status) = v.On.Contains(o.Id) ? (OutputMark.InUse, L.T("in uso", "in use")) : v.Switching == o.Id ? (OutputMark.Switching, L.T("cambio in corso", "switching"))
            : v.Waiting == o.Id ? (OutputMark.Waiting, L.T("assegnata, in attesa", "assigned, waiting")) : v.Next == o.Id ? (OutputMark.Next, L.T("prevista per il prossimo suono", "expected for the next sound")) : (OutputMark.None, "");
        IsEnabled = v.State != AppState.Closed && v.RouteBlocked is null;
        ToolTip = o.Name + (status.Length > 0 ? $"\n{char.ToUpper(status[0])}{status[1..]}" : "") + (o.IsDefault ? "\n" + L.T("Predefinita di Windows", "Windows default") : "")
            + (v.RouteBlocked is { } why ? "\n" + why : v.State == AppState.Closed ? "\n" + v.Entry.Name + L.T(" è chiusa", " is closed") : "");
        AutomationProperties.SetName(this, v.Entry.Name + L.T(" su ", " on ") + o.Name);
        AutomationProperties.SetItemStatus(this, status);
    }
}
