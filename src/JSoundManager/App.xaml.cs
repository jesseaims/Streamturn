using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using JSoundManager.Core;
using JSoundManager.UI;

namespace JSoundManager;

/// <summary>
/// --tray: parte nell'area di notifica. --data cartella: usa altre preferenze, e può girare accanto alla copia normale
/// (serve alle prove).
/// </summary>
public partial class App : Application
{
    private Mutex? _single;
    private EventWaitHandle? _show;
    private SettingsStore? _store;
    private MixerThread? _mixer;
    private TrayIcon? _tray;
    private Feedback? _feedback;
    private MainWindow? _window;
    private Hotkeys? _hotkeys;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        int at = Array.IndexOf(e.Args, "--data");
        bool isolated = at >= 0 && at + 1 < e.Args.Length, tray = e.Args.Contains("--tray");
        var folder = isolated ? Path.GetFullPath(e.Args[at + 1]) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JSoundManager");

        var name = "JSoundManager" + (isolated ? "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(folder.ToLowerInvariant())))[..16] : "");
        _single = new(true, @"Local\" + name, out bool first);
        _show = new(false, EventResetMode.AutoReset, @"Local\" + name + ".Show");
        if (!first)
        {
            if (!tray) _show.Set(); // apre la finestra della copia già attiva
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(Open), null, Timeout.Infinite, false);

        DispatcherUnhandledException += (_, x) => Log(folder, x.Exception);
        try { _store = new(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            L.En = L.FromWindows() == L.English;
            MessageBox.Show(L.T("Impossibile leggere le preferenze in ", "Could not read the preferences in ") + folder + "\n\n" + ex.Message, "JSound Manager", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }
        if (!isolated) Core.Startup.Repair();
        // Al primo avvio vale la lingua di Windows. Chi aveva già una versione precedente resta in italiano finché non sceglie.
        if (_store.Current.Language is not (L.Italian or L.English))
        {
            var start = _store.Fresh ? L.FromWindows() : L.Italian;
            _store.Update(s => s with { Language = start });
        }
        L.En = _store.Current.Language == L.English;

        _mixer = new(_store);
        _tray = new();
        var hotkeys = new Hotkeys(_store, _tray);
        _tray.HotkeyPressed += hotkeys.OnPressed;
        hotkeys.Pressed += (app, action) => _mixer.Post(m => { if (action == HotkeyAction.Mute) m.ToggleMute(app, true); else m.Cycle(app, true); });
        _hotkeys = hotkeys;
        _window = Build();
        _tray.Open += Open;
        _tray.Menu += ShowMenu;
        _mixer.Updated += s => Dispatcher.BeginInvoke(() => _window.Update(s));
        _mixer.Failed += text => Dispatcher.BeginInvoke(() => _window.Fail(text));
        _mixer.Notified += n => Dispatcher.BeginInvoke(() => Tell(n));
        hotkeys.Resume();
        _mixer.Start();
        if (!tray) Open();
        else if (hotkeys.AnyProblem) _tray.Notify(L.T("Scorciatoia non disponibile", "Shortcut unavailable"), L.T("Un altro programma usa una delle tue combinazioni. Apri JSound Manager per vedere quale.", "Another program is using one of your key combinations. Open JSound Manager to see which one."));
    }

    private MainWindow Build()
    {
        var w = new MainWindow(_store!, _mixer!, _hotkeys!);
        w.IsVisibleChanged += (_, _) => { if (!w.IsVisible && w == _window) ExplainTray(); };
        w.LanguageChosen += Relabel;
        return w;
    }

    /// <summary>Cambia lingua senza riavviare: la finestra viene ricreata dov'era, con le Impostazioni aperte.</summary>
    private void Relabel(string code)
    {
        _store!.Update(s => s with { Language = code });
        L.En = code == L.English;
        var old = _window!;
        var place = (old.Left, old.Top, old.Width, old.Height, old.WindowState);
        old.Leaving = true;
        old.Close(); // prima di mostrare la nuova: chiudendosi segnala che nessuna finestra è visibile
        _window = Build();
        (_window.WindowStartupLocation, _window.Left, _window.Top, _window.Width, _window.Height) = (WindowStartupLocation.Manual, place.Left, place.Top, place.Width, place.Height);
        _window.Show();
        if (place.WindowState == WindowState.Maximized) _window.WindowState = WindowState.Maximized;
        _window.Activate();
        _mixer!.Refresh();
        _window.OpenSettings();
    }

    private void Open()
    {
        if (_window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _mixer?.Refresh();
    }

    private void Tell(Notice n)
    {
        _window?.Notify(n);
        if (n.FromHotkey && _store!.Current is { ShowFeedback: true } s && s.App(n.App) is { } app) (_feedback ??= new()).Show(app, n, _window?.Target(app));
    }

    /// <summary>La prima volta che la finestra si chiude, dice dove trovarla.</summary>
    private void ExplainTray()
    {
        if (_window!.Leaving || _store!.Current.TrayExplained) return;
        _store.Update(s => s with { TrayExplained = true });
        _tray!.Notify(L.T("JSound Manager resta attivo", "JSound Manager is still running"), L.T("Le scorciatoie continuano a funzionare. Per uscire usa il menu di questa icona.", "Your shortcuts keep working. To quit, use this icon's menu."));
    }

    private void ShowMenu()
    {
        var open = new MenuItem { Header = L.T("Apri JSound Manager", "Open JSound Manager"), FontWeight = FontWeights.Medium };
        open.Click += (_, _) => Open();
        var exit = new MenuItem { Header = L.T("Esci", "Exit") };
        exit.Click += (_, _) => Quit();
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint, Items = { open, exit } };
        _tray!.Foreground();
        menu.IsOpen = true;
        Dispatcher.BeginInvoke(() => open.Focus(), DispatcherPriority.Input);
    }

    private void Quit() { _window!.Leaving = true; Shutdown(); }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        if (_window is not null) _window.Leaving = true;
        _store?.Save();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose(); // toglie anche le scorciatoie, legate alla sua finestra
        _mixer?.Dispose();
        _store?.Dispose();
        _single?.Dispose();
        base.OnExit(e);
    }

    private static void Log(string folder, Exception ex)
    {
        try { File.AppendAllText(Path.Combine(folder, "errori.log"), $"{DateTime.Now:s} {ex}\n\n"); } catch (IOException) { }
    }
}
