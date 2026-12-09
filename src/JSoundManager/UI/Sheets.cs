using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using JSoundManager.Audio;
using JSoundManager.Core;

namespace JSoundManager.UI;

/// <summary>Contenuto del foglio laterale, aggiornato insieme al quadro.</summary>
public interface ISheet { void Update(Snapshot s); }

/// <summary>Scorciatoie e opzioni di un'app.</summary>
public sealed class AppSheet : StackPanel, ISheet
{
    private readonly SettingsStore _store;
    private readonly Guid _id;
    private readonly List<ShortcutBox> _shortcuts = [];
    private readonly TextBlock _where = new() { Style = Ui.Style("Hint"), Margin = new(0, 0, 0, 12) };
    private readonly Button _follow = new() { Content = L.T("Segui l'uscita predefinita", "Follow the default output") };

    public event Action? Changed, Removed;

    public AppSheet(MixerThread mixer, Hotkeys hotkeys, SettingsStore store, Guid id)
    {
        (_store, _id) = (store, id);
        var name = store.Current.App(id)!.Name;
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            var box = new ShortcutBox(hotkeys, id, name, action) { Margin = new(0, 0, 0, 24) };
            box.Changed += () => Changed?.Invoke();
            _shortcuts.Add(box);
            Children.Add(box);
        }
        Children.Add(new TextBlock { Style = Ui.Style("Section"), Text = L.T("Uscita", "Output"), Margin = new(0, 16, 0, 4) });
        Children.Add(_where);
        _follow.Click += (_, _) => mixer.Post(m => m.FollowDefault(id));
        AutomationProperties.SetName(_follow, name + L.T(": segui l'uscita predefinita", ": follow the default output"));
        Children.Add(_follow);
        var remove = new Button { Content = L.T("Rimuovi dall'elenco", "Remove from list"), Foreground = Ui.Brush("Negative"), Margin = new(0, 40, 0, 0) };
        AutomationProperties.SetName(remove, L.T($"Rimuovi {name} dall'elenco", $"Remove {name} from the list"));
        remove.Click += (_, _) => Removed?.Invoke();
        Children.Add(remove);
    }

    public void FocusShortcut() => _shortcuts[0].FocusField();

    public void Update(Snapshot s)
    {
        if (_store.Current.App(_id) is not { } entry) return;
        foreach (var b in _shortcuts) b.Show(entry);
        if (s.Apps.FirstOrDefault(a => a.Entry.Id == _id) is not { } v) return;
        string Names(IEnumerable<string> ids) => L.Join(ids.Select(id => s.Output(id)?.Name ?? L.T("un'uscita sconosciuta", "an unknown output")));
        _where.Text = v.RouteBlocked ?? (v.State == AppState.Closed ? L.T("L'app è chiusa. Aprila per cambiarle uscita.", "The app is closed. Open it to change its output.")
            : (v.On.Count > 0 ? L.T("Suona su ", "Playing on ") + Names(v.On) : L.T("Prossimo suono su ", "Next sound on ") + Names([v.Next ?? ""])) + (v.Assigned ? L.T(", scelta per quest'app.", ", chosen for this app.") : L.T(", perché segue la predefinita di Windows.", ", because it follows the Windows default.")));
        _follow.Visibility = v is { Assigned: true, State: not AppState.Closed } ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// <summary>Le scorciatoie di tutte le app, in un posto solo.</summary>
public sealed class ShortcutsSheet : StackPanel, ISheet
{
    private readonly Hotkeys _hotkeys;
    private readonly SettingsStore _store;
    private readonly List<(Guid App, ShortcutBox Box)> _boxes = [];
    private string? _shown;

    public event Action? Changed;

    public ShortcutsSheet(Hotkeys hotkeys, SettingsStore store) => (_hotkeys, _store) = (hotkeys, store);

    public void Update(Snapshot s)
    {
        var apps = _store.Current.Apps;
        var signature = string.Join("|", apps.Select(a => a.Id));
        if (signature != _shown)
        {
            _shown = signature;
            Children.Clear();
            _boxes.Clear();
            Children.Add(new TextBlock { Style = Ui.Style("Hint"), Margin = new(0, 0, 0, 24), Text = apps.Count == 0 ? L.T("Aggiungi prima un'app: qui potrai darle una combinazione per il muto e una per cambiare uscita.", "Add an app first: here you can give it one combination for mute and one to switch output.")
                : L.T("Premi un campo, poi la combinazione. Funzionano anche con JSound chiuso nell'area di notifica.", "Press a field, then the key combination. Shortcuts also work with JSound closed to the system tray.") });
            foreach (var a in apps)
            {
                var icon = new Border { Width = 24, Height = 24, Margin = new(0, 0, 12, 0) };
                RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
                AppRow.Icon(icon, a);
                var title = new DockPanel { Margin = new(0, 0, 0, 12) };
                title.Children.Add(icon);
                title.Children.Add(new TextBlock { Style = Ui.Style("Section"), Text = a.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                Children.Add(title);
                foreach (var action in Enum.GetValues<HotkeyAction>())
                {
                    var box = new ShortcutBox(_hotkeys, a.Id, a.Name, action) { Margin = new(0, 0, 0, action == HotkeyAction.Mute ? 12 : 32) };
                    box.Changed += () => Changed?.Invoke();
                    _boxes.Add((a.Id, box));
                    Children.Add(box);
                }
            }
        }
        foreach (var (app, box) in _boxes) if (_store.Current.App(app) is { } entry) box.Show(entry);
    }
}

/// <summary>App con una sessione audio aperta, da aggiungere con un clic.</summary>
public sealed class CandidateList(string empty) : StackPanel
{
    private string? _shown;
    public event Action<string>? Chosen;

    public void Update(IReadOnlyList<Candidate> list)
    {
        var signature = string.Join("\n", list);
        if (signature == _shown) return;
        _shown = signature;
        var focused = (Children.OfType<Button>().FirstOrDefault(b => b.IsKeyboardFocused)?.Tag as Candidate)?.Key;
        Children.Clear();
        if (list.Count == 0) { Children.Add(new TextBlock { Style = Ui.Style("Hint"), Text = empty, Margin = new(8, 0, 8, 0) }); return; }
        foreach (var c in list)
        {
            var line = new DockPanel();
            var image = new Image { Source = AppIcons.For(c.Path), Width = 36, Height = 36, Margin = new(0, 0, 12, 0) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var plus = new Glyph("Plus") { Margin = new(12, 0, 0, 0) };
            DockPanel.SetDock(plus, Dock.Right);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock { Text = c.Name, FontSize = 15, FontWeight = FontWeights.Medium, LineHeight = 20, TextTrimming = TextTrimming.CharacterEllipsis });
            texts.Children.Add(new TextBlock { Style = Ui.Style("Hint"), Text = c.Playing ? L.T("Sta suonando", "Playing") : L.T("In silenzio", "Silent") });
            line.Children.Add(image); line.Children.Add(plus); line.Children.Add(texts);
            var b = new Button { Style = Ui.Style("Row"), Content = line, Tag = c, ToolTip = c.Path };
            AutomationProperties.SetName(b, L.T("Aggiungi ", "Add ") + c.Name);
            AutomationProperties.SetHelpText(b, c.Path); // distingue due app con lo stesso nome
            b.Click += (_, _) => Chosen?.Invoke(c.Path);
            Children.Add(b);
            if (c.Key == focused) b.Focus();
        }
    }
}

public sealed class AddSheet : StackPanel, ISheet
{
    private readonly CandidateList _list = new(L.T("Nessun'altra app sta usando l'audio. Avvia una riproduzione e comparirà qui.", "No other app is using audio. Start playing something and it will appear here.")) { Margin = new(-8, 0, -8, 0) };
    public event Action<string>? Chosen;
    public event Action? Browse;

    public AddSheet()
    {
        Children.Add(new TextBlock { Style = Ui.Style("Hint"), Text = L.T("Con l'audio aperto adesso", "With audio open right now"), Margin = new(0, 0, 0, 8) });
        Children.Add(_list);
        Children.Add(new TextBlock { Style = Ui.Style("Hint"), Text = L.T("Se l'app è chiusa, indica il suo eseguibile", "If the app is closed, choose its executable"), Margin = new(0, 24, 0, 12) });
        var browse = new Button { Content = L.T("Scegli un eseguibile", "Choose an executable") };
        browse.Click += (_, _) => Browse?.Invoke();
        Children.Add(browse);
        _list.Chosen += path => Chosen?.Invoke(path);
    }

    public void Update(Snapshot s) => _list.Update(s.Candidates);
}

public sealed class SettingsSheet : StackPanel, ISheet
{
    private readonly SettingsStore _store;
    private readonly MixerThread _mixer;
    private readonly StackPanel _devices = new() { Margin = new(0, 12, 0, 32) };
    private readonly CheckBox _start = new(), _feedback = new();
    private readonly TextBlock _startHint = new() { Style = Ui.Style("Hint") };
    private string _shown = "";
    private bool _loading;

    /// <summary>«it» o «en»: la finestra va ricreata nella nuova lingua.</summary>
    public event Action<string>? LanguageChosen;

    public SettingsSheet(SettingsStore store, MixerThread mixer)
    {
        (_store, _mixer) = (store, mixer);
        Children.Add(new TextBlock { Style = Ui.Style("Section"), Text = L.T("Lingua", "Language"), Margin = new(0, 0, 0, 12) });
        Children.Add(Languages());
        Children.Add(new TextBlock { Style = Ui.Style("Section"), Text = L.T("Uscite audio", "Audio outputs") });
        Children.Add(new TextBlock { Style = Ui.Style("Hint"), Text = L.T("Quelle accese compaiono accanto alle app e nel giro delle scorciatoie. In Windows non cambia nulla.", "The ones turned on appear next to your apps and in the shortcut cycle. Nothing changes in Windows.") });
        Children.Add(_devices);
        Children.Add(new TextBlock { Style = Ui.Style("Section"), Text = L.T("Avvio e scorciatoie", "Startup and shortcuts"), Margin = new(0, 0, 0, 8) });
        Children.Add(Line(_start, L.T("Avvia con Windows", "Start with Windows"), _startHint));
        Children.Add(Line(_feedback, L.T("Mostra l'esito delle scorciatoie", "Show shortcut results"), new() { Style = Ui.Style("Hint"), Text = L.T("In basso sullo schermo, per un paio di secondi", "At the bottom of the screen, for a couple of seconds") }));
        Children.Add(new TextBlock { Style = Ui.Style("Hint"), Foreground = Ui.Brush("Muted"), Margin = new(0, 32, 0, 0), Text = L.T("Versione ", "Version ") + typeof(App).Assembly.GetName().Version?.ToString(3) + L.T(". Le preferenze restano su questo PC.", ". Your preferences stay on this PC.") });

        _feedback.IsChecked = store.Current.ShowFeedback;
        ShowStartup();
        // Checked e non Click: i lettori di schermo azionano l'interruttore senza un clic.
        Switched(_feedback, on => store.Update(s => s with { ShowFeedback = on }));
        Switched(_start, on =>
        {
            if (_loading) return;
            var why = Startup.Set(on);
            ShowStartup();
            if (why is not null) _startHint.Text = why;
        });
    }

    /// <summary>Due pulsanti affiancati, ciascuno col nome della lingua in quella lingua: si riconosce anche senza leggere l'altra.</summary>
    private Border Languages()
    {
        var pair = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (code, name) in new[] { (L.Italian, "Italiano"), (L.English, "English") })
        {
            bool current = code == L.Code;
            var b = new Button { Content = name, MinWidth = 96, BorderThickness = new(0), Background = current ? Ui.Brush("Pressed") : Brushes.Transparent, Foreground = Ui.Brush(current ? "Text" : "Secondary") };
            if (current) AutomationProperties.SetItemStatus(b, L.T("Selezionata", "Selected"));
            b.Click += (_, _) => { if (code != L.Code) LanguageChosen?.Invoke(code); };
            pair.Children.Add(b);
        }
        return new Border { Child = pair, HorizontalAlignment = HorizontalAlignment.Left, Padding = new(2), Margin = new(0, 0, 0, 32), CornerRadius = new(10), Background = Ui.Brush("Card"), BorderBrush = Ui.Brush("Hairline"), BorderThickness = new(1) };
    }

    private static void Switched(CheckBox c, Action<bool> f) { c.Checked += (_, _) => f(true); c.Unchecked += (_, _) => f(false); }

    private static DockPanel Line(CheckBox toggle, string text, TextBlock? hint, UIElement? icon = null, UIElement? extra = null)
    {
        if (AutomationProperties.GetName(toggle).Length == 0) AutomationProperties.SetName(toggle, text);
        toggle.Margin = new(16, 0, 0, 0);
        var line = new DockPanel { MinHeight = 56 };
        DockPanel.SetDock(toggle, Dock.Right);
        line.Children.Add(toggle);
        if (extra is not null) { DockPanel.SetDock(extra, Dock.Right); line.Children.Add(extra); }
        if (icon is not null) line.Children.Add(icon);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 8, 0, 8) };
        texts.Children.Add(new TextBlock { Text = text, LineHeight = 20, TextWrapping = TextWrapping.Wrap });
        if (hint is not null) texts.Children.Add(hint);
        line.Children.Add(texts);
        return line;
    }

    public void ShowStartup()
    {
        var state = Startup.Read();
        _loading = true;
        _start.IsChecked = state == StartupState.On;
        _loading = false;
        _startHint.Text = state == StartupState.Blocked ? L.T("Disattivato da Gestione attività di Windows. Accendilo per riattivarlo.", "Disabled in Windows Task Manager. Turn it on to enable it again.") : L.T("Parte nell'area di notifica, senza aprire la finestra", "Starts in the system tray, without opening the window");
    }

    public void Update(Snapshot s)
    {
        var signature = string.Join("\n", s.Outputs.Select(o => o with { Enabled = false }));
        if (signature == _shown) return;
        _shown = signature;
        var focused = _devices.Children.OfType<DockPanel>().SelectMany(p => p.Children.OfType<CheckBox>()).FirstOrDefault(c => c.IsKeyboardFocused)?.Tag as string;
        _devices.Children.Clear();
        foreach (var o in s.Outputs.OrderByDescending(o => o.Available))
        {
            var id = o.Id;
            var toggle = new CheckBox { IsChecked = _store.Current.Devices.FirstOrDefault(d => d.Id == id)?.Enabled ?? o.Enabled, Tag = id };
            AutomationProperties.SetName(toggle, L.T("Mostra ", "Show ") + o.Name);
            Switched(toggle, on =>
            {
                _store.Update(x => x with { Devices = [.. x.Devices.Select(d => d.Id == id ? d with { Enabled = on } : d)] });
                _mixer.Refresh();
            });
            Button? forget = null;
            if (!o.Available)
            {
                forget = new() { Content = L.T("Dimentica", "Forget"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 0, 0), ToolTip = L.T("Se la ricolleghi, ricompare", "It comes back if you reconnect it") };
                AutomationProperties.SetName(forget, L.T("Dimentica ", "Forget ") + o.Name);
                forget.Click += (_, _) => { _store.Update(x => x with { Devices = [.. x.Devices.Where(d => d.Id != id)] }); _mixer.Refresh(); };
            }
            var state = o.State switch
            {
                OutputState.Active => o.IsDefault ? L.T("Predefinita di Windows", "Windows default") : null, OutputState.Disabled => L.T("Disattivata in Windows", "Disabled in Windows"),
                OutputState.Unplugged => L.T("Scollegata", "Unplugged"), _ => L.T("Non presente", "Not present"),
            };
            var icon = Ui.OutputIcon(o);
            (icon.Margin, icon.Opacity) = (new(0, 0, o.Badge > 0 ? 12 : 20, 0), o.Available ? 1 : 0.5);
            _devices.Children.Add(Line(toggle, o.Name, state is null ? null : new() { Style = Ui.Style("Hint"), Text = state }, icon, forget));
            if (id == focused) toggle.Focus();
        }
        if (s.Outputs.Count == 0) _devices.Children.Add(new TextBlock { Style = Ui.Style("Hint"), Text = L.T("Windows non rileva nessuna uscita audio", "Windows does not detect any audio output") });
    }
}
