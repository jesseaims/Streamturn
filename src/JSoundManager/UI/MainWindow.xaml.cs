using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using JSoundManager.Core;
using Microsoft.Win32;

namespace JSoundManager.UI;

public partial class MainWindow : Window
{
    private readonly SettingsStore _store;
    private readonly MixerThread _mixer;
    private readonly Hotkeys _hotkeys;
    private readonly Dictionary<Guid, AppRow> _rows = [];
    private readonly CandidateList _suggestions;
    private Snapshot? _last;
    private string? _failure;
    private ISheet? _sheet;
    private Action? _back;

    /// <summary>Vero solo quando si esce davvero: altrimenti la chiusura lascia l'app nell'area di notifica.</summary>
    public bool Leaving { get; set; }

    public MainWindow(SettingsStore store, MixerThread mixer, Hotkeys hotkeys)
    {
        (_store, _mixer, _hotkeys) = (store, mixer, hotkeys);
        InitializeComponent();
        EmptyList.Content = _suggestions = new CandidateList(L.T("Nessuna app sta usando l'audio. Avvia una riproduzione e comparirà qui.", "No app is using audio. Start playing something and it will appear here."));
        _suggestions.Chosen += Add;
        IsVisibleChanged += (_, _) => { Watch(); if (IsVisible) Render(); };
        Activated += (_, _) => (_sheet as SettingsSheet)?.ShowStartup(); // può cambiare da Gestione attività
        StateChanged += (_, _) =>
        {
            Watch();
            // Ingrandita, Windows fa sporgere la finestra dallo schermo quanto il bordo di ridimensionamento.
            Root.Margin = WindowState == WindowState.Maximized ? new(7) : new(0);
        };
        Main.SizeChanged += (_, e) => Fit(e.NewSize);
        Wiring.Attach(Rows, Outputs);
        PreviewKeyDown += OnKey;
    }

    private void Watch() => _mixer.Watched = IsVisible && WindowState != WindowState.Minimized;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!Leaving) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }

    // ---- Banco ------------------------------------------------------------------------

    public void Update(Snapshot s)
    {
        _last = s;
        _failure = null;
        if (IsVisible) Render();
    }

    private void Render()
    {
        if (_last is not { } s || Main.ActualWidth <= 0) return;
        // Un'uscita esclusa compare comunque se un'app sta suonando lì: il banco non nasconde lo stato reale.
        var shown = s.Outputs.Where(o => o.Available && (o.Enabled || s.Apps.Any(a => a.On.Contains(o.Id)))).ToList();
        bool none = s.Apps.Count == 0;
        var desk = Desk.For(Main.ActualWidth, shown.Count);
        RackPanel.Visibility = Wiring.Visibility = desk.Mode == DeskMode.Rack ? Visibility.Visible : Visibility.Collapsed;
        Outputs.Update(shown, s.Outputs);
        foreach (var gone in _rows.Keys.Where(id => s.Apps.All(a => a.Entry.Id != id)).ToList()) { Rows.Children.Remove(_rows[gone]); _rows.Remove(gone); }
        foreach (var v in s.Apps)
        {
            if (!_rows.TryGetValue(v.Entry.Id, out var row))
            {
                _rows[v.Entry.Id] = row = new(_mixer, _hotkeys, v.Entry.Id);
                row.Opened += OpenApp;
                row.Pointed += Wiring.Point;
                row.Moved += Wiring.Trace;
                row.Regarded += () => Wiring.Follow(_rows.Values.FirstOrDefault(r => r.IsMouseOver) ?? _rows.Values.FirstOrDefault(r => r.IsReached));
                Rows.Children.Add(row);
            }
            row.Update(Fresh(v), s, shown, desk);
        }
        Empty.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        if (none) _suggestions.Update(s.Candidates);
        Dispatcher.BeginInvoke(Wiring.Trace, DispatcherPriority.Loaded);
        _sheet?.Update(s);
        var text = _failure ?? _store.Problem ?? _mixer.RoutingUnavailable;
        Problem.Text = text ?? "";
        Problem.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Dopo una modifica fatta qui, la fotografia può essere ancora quella di prima.</summary>
    private AppView Fresh(AppView v) => v with { Entry = _store.Current.App(v.Entry.Id) ?? v.Entry };

    public void Notify(Notice n) { if (_rows.TryGetValue(n.App, out var row)) row.Notify(n); }
    /// <summary>L'uscita scelta per ultima, anche se l'audio non ci è ancora arrivato.</summary>
    public OutputView? Target(AppEntry app) => _last?.Output(app.Output);
    public void Fail(string message) { _failure = message; Render(); }

    private void Fit(Size size)
    {
        bool small = size.Width < 560;
        double pad = small ? 16 : 24;
        Brand.Margin = new(pad, 0, 0, 0);
        Actions.Margin = new(small ? 12 : 24, 0, 0, 0);
        // Da stretta restano le icone, che hanno tooltip e nome accessibile.
        bool icons = size.Width < 780;
        AddLabel.Visibility = KeysLabel.Visibility = SettingsLabel.Visibility = icons ? Visibility.Collapsed : Visibility.Visible;
        BrandName.Visibility = size.Width < 460 ? Visibility.Collapsed : Visibility.Visible;
        AddButton.Padding = KeysButton.Padding = SettingsButton.Padding = new(icons ? 6 : 12, 0, icons ? 6 : 12, 0);
        Problem.Margin = new(pad, 0, pad, 12);
        Empty.Margin = new(pad, 16, pad, 0);
        Sheet.Width = Math.Min(416, size.Width);
        Render();
    }

    // ---- Foglio -----------------------------------------------------------------------

    private void OpenApp(Guid id, bool keys)
    {
        if (_last?.Apps.FirstOrDefault(a => a.Entry.Id == id) is not { } v) return;
        var sheet = new AppSheet(_mixer, _hotkeys, _store, id);
        sheet.Changed += Render;
        sheet.Removed += () => Remove(id);
        Open(v.Entry.Name, sheet, () => { if (_rows.TryGetValue(id, out var row)) row.FocusBack(keys); else AddButton.Focus(); });
        SheetIcon.Visibility = Visibility.Visible;
        (SheetIcon.Child, SheetIcon.Tag) = (null, null);
        AppRow.Icon(SheetIcon, v.Entry);
        if (keys) Dispatcher.BeginInvoke(sheet.FocusShortcut, DispatcherPriority.Input);
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        var sheet = new AddSheet();
        sheet.Chosen += path => { CloseSheet(); Add(path); };
        sheet.Browse += () =>
        {
            var d = new OpenFileDialog { Title = L.T("Scegli l'eseguibile dell'app", "Choose the app's executable"), Filter = L.T("Programmi", "Programs") + " (*.exe)|*.exe", CheckFileExists = true };
            if (d.ShowDialog(this) == true) { CloseSheet(); Add(d.FileName); }
        };
        Open(Tx.AddAnApp, sheet, () => AddButton.Focus());
    }

    private void OnKeys(object sender, RoutedEventArgs e)
    {
        var sheet = new ShortcutsSheet(_hotkeys, _store);
        sheet.Changed += Render;
        Open(Tx.Shortcuts, sheet, () => KeysButton.Focus());
    }

    /// <summary>La lingua scelta nelle Impostazioni: l'app ricrea la finestra.</summary>
    public event Action<string>? LanguageChosen;

    private void OnSettings(object sender, RoutedEventArgs e) => OpenSettings();

    public void OpenSettings()
    {
        var sheet = new SettingsSheet(_store, _mixer);
        sheet.LanguageChosen += code => LanguageChosen?.Invoke(code);
        Open(Tx.Settings, sheet, () => SettingsButton.Focus());
    }

    private void Open(string title, ISheet sheet, Action back)
    {
        bool sliding = _sheet is null && SystemParameters.ClientAreaAnimation;
        (_sheet, _back) = (sheet, back);
        SheetTitle.Text = title;
        SheetIcon.Visibility = Visibility.Collapsed;
        SheetBody.Content = sheet;
        if (_last is not null) sheet.Update(_last);
        Sheet.Visibility = Scrim.Visibility = Visibility.Visible;
        KeyboardNavigation.SetTabNavigation(Main, KeyboardNavigationMode.None);
        if (sliding)
        {
            var t = new TranslateTransform();
            Sheet.RenderTransform = t;
            t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(Sheet.Width, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = Motion.Out });
        }
        Dispatcher.BeginInvoke(() => SheetClose.Focus(), DispatcherPriority.Loaded);
    }

    private void CloseSheet()
    {
        if (_sheet is null) return;
        _sheet = null;
        SheetBody.Content = null;
        Sheet.Visibility = Scrim.Visibility = Visibility.Collapsed;
        KeyboardNavigation.SetTabNavigation(Main, KeyboardNavigationMode.Continue);
        _back?.Invoke();
    }

    private void OnSheetClose(object sender, RoutedEventArgs e) => CloseSheet();
    private void OnScrim(object sender, MouseButtonEventArgs e) => CloseSheet();

    private void Add(string path)
    {
        var entry = AppEntry.From(path);
        if (_store.Current.Apps.FirstOrDefault(a => a.Key == entry.Key) is { } existing)
        {
            if (_rows.TryGetValue(existing.Id, out var row)) { row.Notify(new(existing.Id, NoticeKind.Problem, L.T("È già nell'elenco", "It is already in the list"), false, HotkeyAction.Mute)); row.BringIntoView(); }
            return;
        }
        _store.Update(s => s with { Apps = [.. s.Apps, entry] });
        _mixer.Refresh();
    }

    private void Remove(Guid id)
    {
        _store.Update(s => s with { Apps = [.. s.Apps.Where(a => a.Id != id)] });
        _hotkeys.Resume();
        _back = () => AddButton.Focus();
        CloseSheet();
        _mixer.Refresh();
    }

    // ---- Finestra ---------------------------------------------------------------------

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _sheet is not null) CloseSheet();
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N) OnAdd(this, e);
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.OemComma) OnSettings(this, e);
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.K) OnKeys(this, e);
        else return;
        e.Handled = true;
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void OnMaximize(object sender, RoutedEventArgs e) { if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this); else SystemCommands.MaximizeWindow(this); }
    private void OnHide(object sender, RoutedEventArgs e) => Close();
}
