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
            MessageBox.Show("Impossibile leggere le preferenze in " + folder + "\n\n" + ex.Message, "JSound Manager", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }
        if (!isolated) Core.Startup.Repair();

        _mixer = new(_store);
        _tray = new();
        var hotkeys = new Hotkeys(_store, _tray);
        _tray.HotkeyPressed += hotkeys.OnPressed;
        hotkeys.Pressed += (app, action) => _mixer.Post(m => { if (action == HotkeyAction.Mute) m.ToggleMute(app, true); else m.Cycle(app, true); });
        _window = new(_store, _mixer, hotkeys);
        _tray.Open += Open;
        _tray.Menu += ShowMenu;
        _mixer.Updated += s => Dispatcher.BeginInvoke(() => _window.Update(s));
        _mixer.Failed += text => Dispatcher.BeginInvoke(() => _window.Fail(text));
        _mixer.Notified += n => Dispatcher.BeginInvoke(() => Tell(n));
        hotkeys.Resume();
        _mixer.Start();
        _window.IsVisibleChanged += (_, _) => { if (!_window.IsVisible) ExplainTray(); };
        if (!tray) Open();
        else if (hotkeys.AnyProblem) _tray.Notify("Scorciatoia non disponibile", "Un altro programma usa una delle tue combinazioni. Apri JSound Manager per vedere quale.");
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
        _tray!.Notify("JSound Manager resta attivo", "Le scorciatoie continuano a funzionare. Per uscire usa il menu di questa icona.");
    }

    private void ShowMenu()
    {
        var open = new MenuItem { Header = "Apri JSound Manager", FontWeight = FontWeights.Medium };
        open.Click += (_, _) => Open();
        var exit = new MenuItem { Header = "Esci" };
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
