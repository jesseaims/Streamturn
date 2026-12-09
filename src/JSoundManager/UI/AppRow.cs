using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using JSoundManager.Core;

namespace JSoundManager.UI;

/// <summary>Riga di un'app: chi è e dove suona, muto e volume, uscite. Il cavo che parte da qui lo disegna <see cref="Cables"/>.</summary>
public sealed class AppRow : Panel
{
    private readonly MixerThread _mixer;
    private readonly Hotkeys _hotkeys;
    private readonly Guid _id;
    private readonly Button _head = new() { Style = Ui.Style("Row") };
    private readonly Border _icon = new() { Width = Desk.Icon, Height = Desk.Icon, Margin = new(0, 0, 12, 0) };
    private readonly TextBlock _name = new() { FontSize = 15, FontWeight = FontWeights.Medium, LineHeight = 20, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _where = new() { Style = Ui.Style("Hint"), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _keys = new() { Style = Ui.Style("Icon"), Content = new Glyph("Keyboard") };
    private readonly Button _mute = new() { Style = Ui.Style("Icon") };
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 5, IsMoveToPointEnabled = true };
    private readonly TextBlock _percent = new() { TextAlignment = TextAlignment.Right };
    private readonly Border _strip = new() { CornerRadius = new(10), Background = Ui.Brush("Card"), BorderBrush = Ui.Brush("Hairline"), BorderThickness = new(1) };
    private readonly TextBlock _note = new() { Style = Ui.Style("Hint"), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(7) };

    private List<OutputButton> _buttons = [];
    private IReadOnlyList<OutputView> _outputs = [];
    private string _signature = "";
    private Desk _desk;
    private string? _notice, _plugged;
    private double _fromY, _lastY;
    private bool _loading;
    private long _touched;
    private AppView? _view;
    private Snapshot? _all;

    /// <summary>Avanzamento dello spinotto verso la nuova uscita: parte quando il cambio è verificato.</summary>
    private static readonly DependencyProperty TravelProperty = DependencyProperty.Register("Travel", typeof(double), typeof(AppRow), new(1d, (o, _) => ((AppRow)o).Moved?.Invoke()));

    /// <summary>Apre il foglio dell'app; vero se si è chiesto di impostare le scorciatoie.</summary>
    public event Action<Guid, bool>? Opened;
    public event Action<AppRow, string?>? Pointed;
    public event Action? Moved;
    /// <summary>La riga è sotto il puntatore o ci si è arrivati con la tastiera.</summary>
    public event Action? Regarded;
    public bool IsReached { get; private set; }

    public AppRow(MixerThread mixer, Hotkeys hotkeys, Guid id)
    {
        (_mixer, _hotkeys, _id) = (mixer, hotkeys, id);
        Background = Brushes.Transparent; // anche lo spazio fra i comandi fa parte della riga
        MouseEnter += (_, _) => Regarded?.Invoke();
        MouseLeave += (_, _) => Regarded?.Invoke();
        // Un clic lascia il fuoco nella riga: conta solo quello portato dalla tastiera.
        IsKeyboardFocusWithinChanged += (_, _) => { IsReached = IsKeyboardFocusWithin && InputManager.Current.MostRecentInputDevice is KeyboardDevice; Regarded?.Invoke(); };
        RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.HighQuality);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(_name); texts.Children.Add(_where);
        var more = new Glyph("More") { Margin = new(8, 0, 0, 0) };
        DockPanel.SetDock(more, Dock.Right);
        var head = new DockPanel();
        head.Children.Add(_icon); head.Children.Add(more); head.Children.Add(texts);
        _head.Content = head;
        AutomationProperties.SetLiveSetting(_where, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_note, AutomationLiveSetting.Polite);
        System.Windows.Documents.Typography.SetNumeralAlignment(_percent, FontNumeralAlignment.Tabular);
        foreach (var e in new UIElement[] { _head, _keys, _mute, _volume, _percent, _strip, _note }) Children.Add(e);

        // Con la tastiera si scorre fino alla riga intera, con spazio per il bordo del fuoco.
        RequestBringIntoView += (_, e) => { if (e.TargetObject != this) { e.Handled = true; BringIntoView(new(0, -8, 1, ActualHeight + 16)); } };
        _head.Click += (_, _) => Opened?.Invoke(_id, false);
        _keys.Click += (_, _) => Opened?.Invoke(_id, true);
        _mute.Click += (_, _) => _mixer.Post(m => m.ToggleMute(_id));
        _volume.ValueChanged += (_, e) =>
        {
            if (_loading) return;
            _touched = Environment.TickCount64;
            _percent.Text = $"{e.NewValue:0}";
            _mixer.SetVolume(_id, (float)(Math.Round(e.NewValue) / 100));
        };
        _volume.PreviewMouseWheel += (_, e) => { if (_volume.IsKeyboardFocused) { _volume.Value += Math.Sign(e.Delta) * 2; e.Handled = true; } };
        _noticeTimer.Tick += (_, _) => { _noticeTimer.Stop(); _notice = null; Refresh(); };
        Unloaded += (_, _) => _noticeTimer.Stop();
    }

    public void FocusBack(bool keys) => (keys ? _keys : _head).Focus();

    public void Notify(Notice n)
    {
        // Un cambio riuscito si vede già dal cavo, e un'app chiusa o senza audio dal suo stato.
        _notice = n.Kind == NoticeKind.Problem && !(n.FromHotkey && _view is { HasSession: false }) ? n.Text : null;
        _noticeTimer.Stop();
        if (_notice is not null) _noticeTimer.Start();
        Refresh();
    }

    private void Refresh() { if (_view is not null && _all is not null) Update(_view, _all, _outputs, _desk); }

    public void Update(AppView v, Snapshot all, IReadOnlyList<OutputView> outputs, Desk desk)
    {
        (_view, _all, _outputs, _desk) = (v, all, outputs, desk);
        string Name(string? id) => all.Output(id)?.Name ?? L.T("Un'uscita sconosciuta", "An unknown output");
        string Short(string? id) => Ui.Short(id, all.Outputs);
        var a = v.Entry;
        Set(_name, a.Name);
        Icon(_icon, a);

        Set(_where, v switch
        {
            { Switching: { } to } => L.T("Passa a ", "Switching to ") + Short(to) + "…",
            { State: AppState.Closed } => L.T("Chiusa", "Closed"),
            { State: AppState.NoSession } => L.T("Aperta, non ha ancora suonato", "Open, has not played yet"),
            { State: AppState.Silent, Next: { } next } when desk.Mode != DeskMode.Rack => // altrimenti lo dice il cavo
                 L.T("In silenzio su ", "Silent on ") + Short(next),
            { State: AppState.Silent } => L.T("In silenzio", "Silent"),
            { Muted: true } when desk.Mode == DeskMode.Rack => L.T("In muto", "Muted"),
            { Muted: true } => L.T("In muto su ", "Muted on ") + L.Join(v.On.Select(Short)),
            _ => L.Join(v.On.Select(Short)),
        });
        _where.Foreground = Ui.Brush(v is { State: AppState.Playing } ? "Secondary" : "Muted");

        var note = _notice
            ?? (v.Waiting is { } w ? L.T($"Assegnata a {Name(w)}, ma l'audio in corso non si è spostato. Cambierà alla prossima riproduzione, se l'app non ha un'uscita fissa nelle sue impostazioni.",
                $"Assigned to {Name(w)}, but the current audio has not moved. It will switch the next time the app plays, unless the app sets a fixed output in its own settings.") : null)
            ?? (v.Missing is { } m && v.State != AppState.Closed ? Name(m) + L.T(" non è disponibile. L'app ci tornerà quando la ricolleghi.", " is not available. The app will go back to it when you reconnect it.") : null)
            ?? (v.Uneven ? v.Sessions + L.T(" sessioni con volumi diversi: il cursore le allinea", " sessions with different volumes: the slider evens them out") : null);
        bool refused = (_hotkeys.Problem(_id, HotkeyAction.Mute) ?? _hotkeys.Problem(_id, HotkeyAction.Output)) is not null, broken = refused && note is null;
        if (broken) note = L.T("Una scorciatoia non funziona: premi la tastiera per vedere perché", "A shortcut is not working: press the keyboard to see why");
        Set(_note, note ?? "");
        _note.Foreground = Ui.Brush(_notice is not null || broken ? "Negative" : "Secondary");
        _note.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;

        ShowOutputs(v);

        var unusable = a.Name + (v.State == AppState.Closed ? L.T(" è chiusa", " is closed") : L.T(" non ha ancora suonato", " has not played yet"));
        _mute.IsEnabled = _volume.IsEnabled = v.HasSession;
        if (_mute.Tag as bool? != v.Muted) (_mute.Content, _mute.Tag) = (new Glyph(v.Muted ? "Mute" : "Volume"), v.Muted);
        _mute.Foreground = Ui.Brush(!v.HasSession ? "Cable" : v.Muted ? "Text" : "Secondary");
        _mute.ToolTip = v.HasSession ? (v.Muted ? L.T("Riattiva l'audio", "Unmute") : L.T("Disattiva l'audio", "Mute")) + (a.MuteKey is { } k ? $" ({k})" : "") : unusable;
        AutomationProperties.SetName(_mute, v.Muted ? L.T($"Riattiva l'audio di {a.Name}", $"Unmute {a.Name}") : L.T($"Disattiva l'audio di {a.Name}", $"Mute {a.Name}"));
        AutomationProperties.SetName(_volume, L.T("Volume di ", "Volume of ") + a.Name);
        _volume.Foreground = Ui.Brush(v is { HasSession: true, Muted: false } ? "Text" : "Cable");
        // Mentre si trascina, i valori di ritorno sono già vecchi.
        if (Environment.TickCount64 - _touched > 600)
        {
            _loading = true;
            _volume.Value = Math.Round(v.Volume * 100);
            _loading = false;
            Set(_percent, $"{_volume.Value:0}");
        }
        _percent.Foreground = Ui.Brush(v.HasSession && !v.Muted ? "Text" : "Muted");
        _name.Foreground = Ui.Brush(v.State == AppState.Closed ? "Secondary" : "Text");
        _icon.Opacity = v.State == AppState.Closed ? 0.5 : 1;

        bool assigned = a.MuteKey is not null || a.OutputKey is not null;
        _keys.Foreground = Ui.Brush(refused ? "Negative" : assigned ? "Text" : "Muted");
        _keys.ToolTip = assigned ? L.T("Scorciatoie\nMute: ", "Shortcuts\nMute: ") + (a.MuteKey?.ToString() ?? L.T("nessuna", "none")) + L.T("\nCambia uscita: ", "\nSwitch output: ") + (a.OutputKey?.ToString() ?? L.T("nessuna", "none")) : L.T("Imposta le scorciatoie", "Set shortcuts");
        AutomationProperties.SetName(_keys, L.T("Scorciatoie di ", "Shortcuts for ") + a.Name);
        _head.ToolTip = L.T("Opzioni di ", "Options for ") + a.Name;
        AutomationProperties.SetName(_head, L.T("Scorciatoie e opzioni di ", "Shortcuts and options for ") + a.Name);
        InvalidateMeasure();
    }

    public static void Icon(Border box, AppEntry a)
    {
        if (box.Tag as string == a.Path) return;
        if (AppIcons.For(a.Path) is { } image) (box.Child, box.Background, box.Tag) = (new Image { Source = image }, null, a.Path);
        else if (box.Child is null)
        {
            (box.Background, box.CornerRadius) = (Ui.Brush("Raised"), new(8));
            box.Child = new TextBlock { Text = a.Name[..1].ToUpperInvariant(), FontSize = 15, FontWeight = FontWeights.Medium, Foreground = Ui.Brush("Secondary"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
    }

    private void ShowOutputs(AppView v)
    {
        var signature = string.Join("|", _outputs.Select(o => $"{o.Id}{o.Kind}{o.Badge}"));
        if (signature != _signature)
        {
            _signature = signature;
            var focused = _buttons.Find(b => b.IsKeyboardFocused)?.DeviceId;
            foreach (var b in _buttons) Children.Remove(b);
            _buttons = [];
            foreach (var o in _outputs)
            {
                var b = new OutputButton { DeviceId = o.Id, Content = Ui.OutputIcon(o) };
                b.Click += (_, _) => { _notice = null; _mixer.Post(m => m.Route(_id, b.DeviceId)); };
                b.MouseEnter += (_, _) => Pointed?.Invoke(this, b.DeviceId);
                b.MouseLeave += (_, _) => Pointed?.Invoke(this, null);
                b.GotKeyboardFocus += (_, _) => Pointed?.Invoke(this, b.DeviceId);
                b.LostKeyboardFocus += (_, _) => Pointed?.Invoke(this, null);
                Children.Insert(Children.IndexOf(_note), b);
                _buttons.Add(b);
                if (o.Id == focused) b.Focus();
            }
            _strip.Visibility = _outputs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        for (int i = 0; i < _outputs.Count; i++) _buttons[i].Describe(v, _outputs[i]);
    }

    // ---- Cavo -------------------------------------------------------------------------

    public bool HasCable => _desk.Mode == DeskMode.Rack && _view is { State: not AppState.Closed };
    public bool Lit => _view is { State: AppState.Playing, Muted: false };
    public string? Main => _view is null ? null : _view.On.Count > 0 ? _view.On[0] : _view.Next;
    public Point Socket => new(_desk.Pad + Desk.Icon + 12 + _desk.Name + 16 + 40 + 40 + _desk.Slider + 40 + 16 + _desk.StripWidth, Desk.RowHeight / 2);

    /// <summary>Le uscite a cui arriva il cavo, e quella richiesta che l'audio non ha ancora raggiunto.</summary>
    public IEnumerable<(string Output, bool Dashed)> Ends
    {
        get
        {
            if (_view is not { } v) yield break;
            if (v.On.Count > 0) foreach (var o in v.On) yield return (o, false);
            else if (v.Next is { } next) yield return (next, false);
            if ((v.Waiting ?? v.Switching) is { } target && !v.On.Contains(target) && target != Main) yield return (target, true);
        }
    }

    /// <summary>Altezza a cui disegnare lo spinotto: quella finale, o un punto intermedio se sta cambiando uscita.</summary>
    public double Glide(string output, double y)
    {
        if (_plugged != output)
        {
            bool travel = _plugged is not null && IsVisible && SystemParameters.ClientAreaAnimation;
            (_fromY, _plugged) = (_lastY, output);
            BeginAnimation(TravelProperty, travel ? new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(400)) { EasingFunction = Motion.Out } : null);
            if (travel) return _lastY;
        }
        double t = (double)GetValue(TravelProperty);
        return _lastY = t >= 1 ? y : _fromY + (y - _fromY) * t;
    }

    // ---- Disposizione -----------------------------------------------------------------

    protected override Size MeasureOverride(Size available)
    {
        if (_desk.Width <= 0) return new(0, 0);
        _head.Measure(new(_desk.Name + Desk.Icon + 28, 56));
        _keys.Measure(new(32, 32));
        _mute.Measure(new(32, 32));
        _volume.Measure(new(_desk.Slider, 32));
        _percent.Measure(new(32, 20));
        _strip.Measure(new(_desk.StripWidth, _desk.Lines * Desk.Cell + 4));
        foreach (var b in _buttons) b.Measure(new(Desk.Cell, Desk.Cell));
        _note.Measure(new(Math.Max(0, _desk.Width - NoteX - _desk.Pad), double.PositiveInfinity));
        return new(_desk.Width, _desk.Height + (_note.Visibility == Visibility.Visible ? _note.DesiredSize.Height + 8 : 0));
    }

    private double NoteX => _desk.Pad + (_desk.Mode == DeskMode.Stack ? 0 : Desk.Icon + 12);

    protected override Size ArrangeOverride(Size final)
    {
        var d = _desk;
        if (d.Width <= 0) return final;
        bool stack = d.Mode == DeskMode.Stack;
        // La testata sporge di 8 per lato: il fondo al passaggio abbraccia icona e testo senza spostarli dalla colonna.
        _head.Arrange(new(d.Pad - 8, 8, Desk.Icon + 12 + d.Name + 16, 56));
        double kx = d.Pad + Desk.Icon + 12 + d.Name + (stack ? 8 : 16);
        _keys.Arrange(new(kx, 20, 32, 32));
        double x = stack ? d.Pad : kx + 40, y = stack ? 64 : 20;
        _mute.Arrange(new(x, y, 32, 32));
        _volume.Arrange(new(x + 40, y, d.Slider, 32));
        _percent.Arrange(new(x + 40 + d.Slider + 8, y + 6, 32, 20));
        double sx = stack ? d.Pad : x + 40 + d.Slider + 40 + 16, sy = stack ? 104 : 18;
        _strip.Arrange(new(sx, sy, d.StripWidth, d.Lines * Desk.Cell + 4));
        for (int i = 0; i < _buttons.Count; i++) _buttons[i].Arrange(new(sx + 2 + i % d.PerLine * Desk.Cell, sy + 2 + i / d.PerLine * Desk.Cell, Desk.Cell, Desk.Cell));
        _note.Arrange(new(NoteX, d.Height - 4, Math.Max(0, d.Width - NoteX - d.Pad), _note.DesiredSize.Height));
        return final;
    }

    /// <summary>Scrive solo se cambia, così i lettori di schermo non ripetono.</summary>
    private static void Set(TextBlock t, string text) { if (t.Text != text) t.Text = text; }
}
