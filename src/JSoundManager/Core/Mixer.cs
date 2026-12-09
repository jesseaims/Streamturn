using System.IO;
using JSoundManager.Audio;

namespace JSoundManager.Core;

public enum AppState { Closed, NoSession, Silent, Playing }

/// <param name="Badge">Numero che distingue le uscite con la stessa icona; 0 se è l'unica.</param>
public sealed record OutputView(string Id, string Name, OutputKind Kind, OutputState State, bool Enabled, bool IsDefault, int Badge)
{
    public bool Available => State == OutputState.Active;
}

/// <param name="On">Uscite su cui l'app sta suonando adesso, lette dalle sessioni.</param>
/// <param name="Next">Uscita prevista per il prossimo suono, quando l'app tace.</param>
/// <param name="Waiting">Uscita assegnata che l'audio in corso non ha seguito.</param>
/// <param name="Missing">Uscita assegnata ma non disponibile.</param>
/// <param name="Assigned">L'app ha un'uscita propria invece di seguire la predefinita.</param>
/// <param name="Switching">Cambio richiesto e non ancora verificato.</param>
/// <param name="RouteBlocked">Motivo per cui a quest'app non si può cambiare uscita.</param>
public sealed record AppView(AppEntry Entry, AppState State, int Sessions, float Volume, bool Muted, bool Uneven,
    IReadOnlyList<string> On, string? Next, string? Waiting, string? Missing, bool Assigned, string? Switching, string? RouteBlocked)
{
    public bool HasSession => State >= AppState.Silent;
}

/// <summary>App con una sessione audio che non è ancora nell'elenco.</summary>
public sealed record Candidate(string Key, string Path, string Name, bool Playing);

public sealed record Snapshot(IReadOnlyList<OutputView> Outputs, IReadOnlyList<AppView> Apps, IReadOnlyList<Candidate> Candidates)
{
    public OutputView? Output(string? id) => id is null ? null : Outputs.FirstOrDefault(o => o.Id == id);
}

public enum NoticeKind { Done, Waiting, Problem }

/// <summary>Esito di un comando, da mostrare all'utente.</summary>
public sealed record Notice(Guid App, NoticeKind Kind, string Text, bool FromHotkey, HotkeyAction About);

/// <summary>
/// Logica dell'app: raggruppa le sessioni, applica volume e muto, cambia uscita e verifica il risultato.
/// Non ha un thread proprio: tutti i metodi vanno chiamati dallo stesso (vedi MixerThread).
/// </summary>
public sealed class Mixer(IAudioBackend audio, IAppRouter router, IProcesses processes, SettingsStore store, Func<long>? clock = null)
{
    public const int VerifyMs = 2500, SettleMs = 400;
    private const int ReturnMs = 6000, ReturnStepMs = 1000;
    private const float Same = 0.005f;

    private sealed class Track
    {
        public bool Started;
        public Dictionary<string, (float Volume, bool Muted)> Seen = [];
        public List<AudioSession> Sessions = [];
        public IReadOnlyList<int> Running = [];
        public bool Shared;
        /// <summary>Da quando l'uscita scelta è tornata; -1 mentre è assente, null se non è mai mancata.</summary>
        public long? Back;
        public long Retry;
        public bool Torn;
        public Change? Pending;
    }
    private sealed record Change(string Target, long Since, bool WasPlaying, bool FromHotkey);

    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private readonly Dictionary<Guid, Track> _tracks = [];
    private readonly Dictionary<string, string> _names = [];
    private long _processesRead = long.MinValue;

    public event Action<Notice>? Notified;
    /// <summary>C'è un cambio da verificare: conviene aggiornare spesso.</summary>
    public bool Busy => _tracks.Values.Any(t => t.Pending is not null);
    public string? RoutingUnavailable => router.Unavailable;

    // ---- Aggiornamento ----------------------------------------------------------------

    public Snapshot Tick()
    {
        var outputs = Outputs();
        var byApp = new Dictionary<string, List<(AudioSession Session, AppProcess App)>>();
        foreach (var s in audio.Sessions())
            if (processes.Of(s.Pid) is { } app)
            {
                if (!byApp.TryGetValue(app.Key, out var list)) byApp[app.Key] = list = [];
                list.Add((s, app));
            }

        long now = _clock();
        bool readProcesses = _processesRead == long.MinValue || now - _processesRead >= 1500;
        if (readProcesses) _processesRead = now;

        var views = new List<AppView>();
        var entries = store.Current.Apps;
        foreach (var gone in _tracks.Keys.Where(id => entries.All(a => a.Id != id)).ToList()) _tracks.Remove(gone);
        foreach (var a in entries)
        {
            if (!_tracks.TryGetValue(a.Id, out var t)) _tracks[a.Id] = t = new();
            var mine = byApp.GetValueOrDefault(a.Key) ?? [];
            t.Sessions = [.. mine.Select(m => m.Session)];
            t.Shared = mine.Count > 0 && mine.All(m => m.App.Shared);
            if (mine.Count > 0) t.Running = [.. mine.Where(m => !m.App.Shared).Select(m => m.Session.Pid).Distinct()];
            else if (readProcesses || !t.Started || t.Running.Any(p => processes.Of(p) is null)) t.Running = processes.Running(a.Key, Path.GetFileName(a.Path));
            if (t.Running.Count > 0 && processes.Of(t.Running[0]) is { } p && !p.Path.Equals(a.Path, StringComparison.OrdinalIgnoreCase)) Moved(a, p.Path, t);
            Sync(a.Id, t, outputs);
            t.Started = true;
            Return(a.Id, t, outputs);
            Verify(a, t, outputs);
            views.Add(View(store.Current.App(a.Id) ?? a, t, outputs));
        }

        var candidates = byApp.Where(g => entries.All(a => a.Key != g.Key))
            .Select(g => new Candidate(g.Key, g.Value[0].App.Path, Name(g.Value[0].App.Path), g.Value.Any(x => x.Session.Playing)))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new(outputs, views, candidates);
    }

    private string Name(string path) => _names.TryGetValue(path, out var n) ? n : _names[path] = AppEntry.NameOf(path);

    /// <summary>Uscite attive più quelle già viste, con la preferenza salvata. Una uscita nuova parte abilitata.</summary>
    private List<OutputView> Outputs()
    {
        var found = audio.Outputs();
        var prefs = store.Current.Devices;
        var seen = found.Where(d => d.State == OutputState.Active).ToList();
        if (seen.Any(d => !prefs.Any(p => p.Id == d.Id && p.Name == d.Name && p.Kind == d.Kind)))
            store.Update(s => s with
            {
                Devices = [.. s.Devices.Select(p => seen.FirstOrDefault(d => d.Id == p.Id) is { } d ? p with { Name = d.Name, Kind = d.Kind } : p),
                    .. seen.Where(d => s.Devices.All(p => p.Id != d.Id)).Select(d => new DevicePref(d.Id, d.Name, d.Kind))],
            });
        // L'ordine è quello in cui le uscite sono state viste la prima volta: non cambia scollegando e ricollegando.
        var list = new List<OutputView>();
        foreach (var p in store.Current.Devices)
        {
            var d = found.FirstOrDefault(d => d.Id == p.Id);
            list.Add(new(p.Id, p.Name, p.Kind, d?.State ?? OutputState.NotPresent, p.Enabled, d?.IsDefault == true, 0));
        }
        var count = list.GroupBy(o => Glyph(o.Kind)).ToDictionary(g => g.Key, g => g.Count());
        var number = new Dictionary<int, int>();
        return [.. list.Select(o => count[Glyph(o.Kind)] < 2 ? o : o with { Badge = number[Glyph(o.Kind)] = number.GetValueOrDefault(Glyph(o.Kind)) + 1 })];
    }

    /// <summary>Tipi disegnati con la stessa icona.</summary>
    private static int Glyph(OutputKind k) => k is OutputKind.Line or OutputKind.Digital or OutputKind.Other ? (int)OutputKind.Speakers : (int)k;

    /// <summary>L'eseguibile ha cambiato cartella, di solito per un aggiornamento: per Windows è un'app nuova e l'uscita scelta va ripetuta.</summary>
    private void Moved(AppEntry a, string path, Track t)
    {
        store.Update(s => s.With(a.Id, x => x with { Path = path }));
        if (a.Output is null || t.Shared) return;
        try { if (router.Assigned(t.Running[0]) is null) router.Assign(t.Running[0], a.Output); }
        catch (RoutingException) { /* l'app resta sulla predefinita e la riga lo mostra */ }
    }

    /// <summary>
    /// Se l'uscita scelta sparisce, Windows porta l'audio sulla predefinita e nasconde l'assegnazione. Quando torna la
    /// ripristina, ma l'audio in corso resta dov'è: per riportarlo bisogna ripetere il cambio.
    /// </summary>
    private void Return(Guid id, Track t, List<OutputView> outputs)
    {
        var assigned = AssignedTo(t);
        // Una scelta fatta nelle Impostazioni di Windows vale quanto una fatta qui.
        if (t.Pending is null && assigned is not null && outputs.Exists(o => o.Id == assigned && o.Available))
            store.Update(s => s.App(id)!.Output == assigned ? s : s.With(id, x => x with { Output = assigned }));
        var chosen = store.Current.App(id)!.Output;
        if (chosen is null) { t.Back = null; return; }
        if (!outputs.Exists(o => o.Id == chosen && o.Available)) { t.Back = -1; return; }
        if (t.Back is null) return;
        if (t.Back < 0) (t.Back, t.Retry, t.Torn) = (_clock(), _clock(), false);
        // Appena tornata, l'uscita può non accettare ancora audio: si insiste per qualche secondo.
        if (_clock() - t.Back > ReturnMs) { t.Back = null; return; }
        if (t.Pending is not null || assigned != chosen && !t.Torn || _clock() < t.Retry || !t.Sessions.Exists(s => s.Playing && s.DeviceId != chosen)) return;
        t.Retry = _clock() + ReturnStepMs;
        try
        {
            t.Torn = true; // fra le due chiamate l'app è senza assegnazione: se la seconda fallisce va ripetuta
            foreach (int pid in t.Running) { router.Assign(pid, null); router.Assign(pid, chosen); }
            t.Torn = false;
        }
        catch (RoutingException) { /* la riga continua a mostrare dove si sente */ }
    }

    /// <summary>
    /// Una sessione nata mentre JSound è aperto prende volume e muto della riga: Windows ne ricorda di diversi per ogni
    /// uscita. Su una sessione già nota vale invece l'ultimo che l'ha cambiata, anche se è il mixer di Windows.
    /// </summary>
    private void Sync(Guid id, Track t, List<OutputView> outputs)
    {
        var a = store.Current.App(id)!;
        var seen = new Dictionary<string, (float, bool)>();
        if (t.Started && (a.Volume is not null || a.Muted is not null))
        {
            var fresh = t.Sessions.Where(s => !t.Seen.ContainsKey(s.InstanceId) && (a.Volume is { } v && Math.Abs(s.Volume - v) > Same || a.Muted is { } m && s.Muted != m)).Select(s => s.InstanceId).ToHashSet();
            if (fresh.Count > 0 && audio.Apply(fresh, a.Volume, a.Muted) > 0)
                t.Sessions = [.. t.Sessions.Select(s => fresh.Contains(s.InstanceId) ? s with { Volume = a.Volume ?? s.Volume, Muted = a.Muted ?? s.Muted } : s)];
        }
        if (Main(t, outputs) is { } main)
        {
            bool known = t.Seen.TryGetValue(main.InstanceId, out var old);
            bool changed = known && (Math.Abs(old.Volume - main.Volume) > Same || old.Muted != main.Muted);
            if ((!t.Started || changed || a.Volume is null || a.Muted is null) && (a.Volume != main.Volume || a.Muted != main.Muted))
                store.Update(s => s.With(id, x => x with { Volume = main.Volume, Muted = main.Muted }));
        }
        foreach (var s in t.Sessions) seen[s.InstanceId] = (s.Volume, s.Muted);
        t.Seen = seen;
    }

    /// <summary>Sessione che rappresenta la riga: una che suona, altrimenti una sull'uscita prevista.</summary>
    private AudioSession? Main(Track t, List<OutputView> outputs)
    {
        if (t.Sessions.Count == 0) return null;
        if (t.Sessions.Find(s => s.Playing) is { } playing) return playing;
        var next = Expected(AssignedTo(t), outputs);
        return t.Sessions.Find(s => s.DeviceId == next) ?? t.Sessions[0];
    }

    private string? AssignedTo(Track t)
    {
        if (t.Shared || router.Unavailable is not null) return null;
        int pid = t.Running.Count > 0 ? t.Running[0] : 0;
        if (pid == 0) return null;
        try { return router.Assigned(pid) is { } id ? Find(id) : null; } catch (RoutingException) { return null; }

        // Windows può restituire lo stesso identificativo con maiuscole diverse.
        string Find(string id) => audio.Outputs().FirstOrDefault(o => o.Id.Equals(id, StringComparison.OrdinalIgnoreCase))?.Id ?? id;
    }

    private static string? Expected(string? assigned, List<OutputView> outputs) =>
        (outputs.Find(o => o.Id == assigned && o.Available) ?? outputs.Find(o => o.IsDefault))?.Id;

    private AppView View(AppEntry a, Track t, List<OutputView> outputs)
    {
        var playing = t.Sessions.FindAll(s => s.Playing);
        var assigned = AssignedTo(t);
        bool there = outputs.Any(o => o.Id == assigned && o.Available);
        var missing = assigned is not null && !there ? assigned : assigned is null && a.Output is { } chosen && !outputs.Any(o => o.Id == chosen && o.Available) ? chosen : null;
        var on = playing.Select(s => s.DeviceId).Distinct().ToList();
        var relevant = playing.Count > 0 ? playing : t.Sessions;
        var main = Main(t, outputs);
        var state = playing.Count > 0 ? AppState.Playing : t.Sessions.Count > 0 ? AppState.Silent : t.Running.Count > 0 ? AppState.NoSession : AppState.Closed;
        return new(a, state, relevant.Count,
            main?.Volume ?? a.Volume ?? 1, relevant.Count > 0 ? relevant.All(s => s.Muted) : a.Muted ?? false,
            playing.Count > 1 && playing.Exists(s => Math.Abs(s.Volume - playing[0].Volume) > Same || s.Muted != playing[0].Muted),
            on, playing.Count == 0 && state != AppState.Closed && !t.Shared ? Expected(assigned, outputs) : null,
            t.Pending is null && there && on.Exists(d => d != assigned) ? assigned : null,
            missing, assigned is not null || missing is not null, t.Pending?.Target, Blocked(t));
    }

    private string? Blocked(Track t) => router.Unavailable ?? (t.Shared
        ? L.T("L'audio di quest'app passa da WebView2, che Windows tratta come un solo programma: cambiare uscita sposterebbe anche altre app",
            "This app's audio goes through WebView2, which Windows treats as a single program: changing its output would move other apps too") : null);

    // ---- Comandi ----------------------------------------------------------------------

    public void SetVolume(Guid id, float volume)
    {
        if (!Ready(id, HotkeyAction.Mute, false, out var a, out var t)) return;
        volume = Math.Clamp(volume, 0, 1);
        if (Apply(t, volume, null)) store.Update(s => s.With(id, x => x with { Volume = volume }));
        else Notify(a, NoticeKind.Problem, L.T("Windows non ha cambiato il volume", "Windows did not change the volume"), false, HotkeyAction.Mute);
    }

    /// <summary>Cambia solo il muto: il volume impostato resta quello di prima.</summary>
    public void ToggleMute(Guid id, bool fromHotkey = false)
    {
        if (!Ready(id, HotkeyAction.Mute, fromHotkey, out var a, out var t)) return;
        var relevant = t.Sessions.Exists(s => s.Playing) ? t.Sessions.FindAll(s => s.Playing) : t.Sessions;
        bool mute = !relevant.All(s => s.Muted);
        if (!Apply(t, null, mute)) { Notify(a, NoticeKind.Problem, L.T("Windows non ha cambiato lo stato dell'audio", "Windows did not change the audio state"), fromHotkey, HotkeyAction.Mute); return; }
        store.Update(s => s.With(id, x => x with { Muted = mute }));
        Notify(a, NoticeKind.Done, mute ? L.T("Audio disattivato", "Muted") : L.T("Audio attivo, volume ", "Unmuted, volume ") + $"{relevant[0].Volume * 100:0}%", fromHotkey, HotkeyAction.Mute);
    }

    /// <summary>Applica a tutte le sessioni dell'app, poi rilegge: vale solo ciò che Windows conferma.</summary>
    private bool Apply(Track t, float? volume, bool? muted)
    {
        var ids = t.Sessions.Select(s => s.InstanceId).ToHashSet();
        audio.Apply(ids, volume, muted);
        var after = audio.Sessions().Where(s => ids.Contains(s.InstanceId)).ToList();
        t.Sessions = after;
        foreach (var s in after) t.Seen[s.InstanceId] = (s.Volume, s.Muted);
        return after.Count > 0 && after.All(s => (volume is not { } v || Math.Abs(s.Volume - v) <= Same) && (muted is not { } m || s.Muted == m));
    }

    /// <summary>Manda l'app su un'uscita. L'esito arriva con Notified, dopo la verifica.</summary>
    public void Route(Guid id, string deviceId, bool fromHotkey = false)
    {
        Tick();
        if (!Reachable(id, fromHotkey, out var a, out var t)) return;
        var outputs = Outputs();
        if (outputs.Find(o => o.Id == deviceId) is not { Available: true } target)
        {
            Notify(a, NoticeKind.Problem, (outputs.Find(o => o.Id == deviceId)?.Name is { } gone ? gone + L.T(" non è collegata", " is not connected") : L.T("L'uscita scelta non è collegata", "The chosen output is not connected")), fromHotkey, HotkeyAction.Output);
            return;
        }
        try
        {
            foreach (int pid in t.Running) router.Assign(pid, target.Id);
            if (AssignedTo(t) != target.Id) throw new RoutingException(L.T("Windows non ha registrato il cambio di uscita", "Windows did not record the output change"));
        }
        catch (RoutingException ex) { t.Pending = null; Notify(a, NoticeKind.Problem, ex.Message, fromHotkey, HotkeyAction.Output); return; }
        store.Update(s => s.With(id, x => x with { Output = target.Id }));
        t.Pending = new(target.Id, _clock(), t.Sessions.Exists(s => s.Playing), fromHotkey);
    }

    /// <summary>Uscita successiva fra quelle abilitate e collegate.</summary>
    public void Cycle(Guid id, bool fromHotkey = false)
    {
        Tick();
        if (!Reachable(id, fromHotkey, out var a, out var t)) return;
        var outputs = Outputs();
        // Si parte dall'ultima scelta, anche se è ancora in verifica: due pressioni rapide fanno due passi.
        var from = t.Pending?.Target ?? outputs.Find(o => o.Id == AssignedTo(t) && o.Available)?.Id
            ?? t.Sessions.Find(s => s.Playing)?.DeviceId ?? outputs.Find(o => o.IsDefault)?.Id;
        int at = outputs.FindIndex(o => o.Id == from);
        for (int i = 1; i <= outputs.Count; i++)
            if (outputs[(at + i + outputs.Count) % outputs.Count] is { Enabled: true, Available: true } next && next.Id != from) { Route(id, next.Id, fromHotkey); return; }
        Notify(a, NoticeKind.Problem, L.T("Nessun'altra uscita disponibile", "No other output available"), fromHotkey, HotkeyAction.Output);
    }

    /// <summary>Toglie l'uscita propria: l'app torna a seguire la predefinita di Windows.</summary>
    public void FollowDefault(Guid id)
    {
        Tick();
        if (!Reachable(id, false, out var a, out var t)) return;
        try
        {
            foreach (int pid in t.Running) router.Assign(pid, null);
            if (AssignedTo(t) is not null) throw new RoutingException(L.T("Windows non ha tolto l'uscita assegnata", "Windows did not remove the assigned output"));
        }
        catch (RoutingException ex) { Notify(a, NoticeKind.Problem, ex.Message, false, HotkeyAction.Output); return; }
        t.Pending = null;
        store.Update(s => s.With(id, x => x with { Output = null }));
        Notify(a, NoticeKind.Done, L.T("Segue l'uscita predefinita di Windows", "Follows the Windows default output"), false, HotkeyAction.Output);
    }

    /// <summary>Confronta il cambio richiesto con le sessioni reali.</summary>
    private void Verify(AppEntry a, Track t, List<OutputView> outputs)
    {
        if (t.Pending is not { } p) return;
        string Name(string id) => outputs.Find(o => o.Id == id)?.Name ?? L.T("un'altra uscita", "another output");
        var playing = t.Sessions.FindAll(s => s.Playing);
        long elapsed = _clock() - p.Since;
        void End(NoticeKind kind, string text) { t.Pending = null; Notify(a, kind, text, p.FromHotkey, HotkeyAction.Output); }

        if (outputs.Find(o => o.Id == p.Target) is not { Available: true }) End(NoticeKind.Problem, Name(p.Target) + L.T(" si è scollegata durante il cambio", " was disconnected during the switch"));
        else if (t.Sessions.Count == 0 && t.Running.Count == 0) End(NoticeKind.Problem, L.T("Si è chiusa durante il cambio", "It closed during the switch"));
        else if (playing.Count > 0 && playing.All(s => s.DeviceId == p.Target)) End(NoticeKind.Done, Name(p.Target));
        else if (playing.Count == 0 && elapsed >= (p.WasPlaying ? VerifyMs : SettleMs)) End(NoticeKind.Waiting, L.T("Dal prossimo suono: ", "From the next sound: ") + Name(p.Target));
        else if (elapsed >= VerifyMs)
        {
            var stays = L.Join(playing.Where(s => s.DeviceId != p.Target).Select(s => Name(s.DeviceId)).Distinct());
            End(NoticeKind.Waiting, (playing.Exists(s => s.DeviceId == p.Target) ? L.T("Una parte dell'audio resta su ", "Part of the audio stays on ") : L.T("L'audio in corso resta su ", "The current audio stays on ")) + stays);
        }
    }

    private bool Reachable(Guid id, bool fromHotkey, out AppEntry a, out Track t)
    {
        a = store.Current.App(id)!;
        t = _tracks.GetValueOrDefault(id)!;
        if (a is null || t is null) return false;
        var why = t.Sessions.Count == 0 && t.Running.Count == 0 ? Absent(t) : Blocked(t);
        if (why is not null) Notify(a, NoticeKind.Problem, why, fromHotkey, HotkeyAction.Output);
        return why is null;
    }

    private bool Ready(Guid id, HotkeyAction about, bool fromHotkey, out AppEntry a, out Track t)
    {
        Tick();
        a = store.Current.App(id)!;
        t = _tracks.GetValueOrDefault(id)!;
        if (a is null || t is null) return false;
        if (t.Sessions.Count == 0) Notify(a, NoticeKind.Problem, Absent(t), fromHotkey, about);
        return t.Sessions.Count > 0;
    }

    private static string Absent(Track t) => t.Running.Count == 0 ? L.T("È chiusa", "It is closed") : L.T("È aperta, ma non ha ancora riprodotto audio", "It is open, but has not played audio yet");

    private void Notify(AppEntry a, NoticeKind kind, string text, bool fromHotkey, HotkeyAction about) => Notified?.Invoke(new(a.Id, kind, text, fromHotkey, about));
}
