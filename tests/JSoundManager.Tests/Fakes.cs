using System.IO;
using JSoundManager.Audio;
using JSoundManager.Core;

namespace JSoundManager.Tests;

/// <summary>Windows simulato: dispositivi, processi, sessioni e uscite assegnate, con il volume ricordato per ogni uscita.</summary>
internal sealed class FakeWindows : IAudioBackend, IAppRouter, IProcesses, IDisposable
{
    public readonly List<OutputDevice> Devices = [];
    public readonly List<AudioSession> Live = [];
    public readonly Dictionary<int, AppProcess> Open = [];
    public readonly Dictionary<string, string?> Policy = [];
    public readonly HashSet<int> Stuck = []; // non seguono il cambio di uscita
    public readonly List<Notice> Notices = [];
    public readonly string Folder = Path.Combine(Path.GetTempPath(), "JSoundManager.Tests", Guid.NewGuid().ToString("N"));
    public readonly SettingsStore Store;
    public readonly Mixer Mixer;
    public long Now;
    public string? Unavailable { get; set; }
    public bool Ignore; // accetta la chiamata ma non registra nulla
    public string? Refuse; // uscita non ancora pronta
    private int _next;

    public FakeWindows(params string[] devices)
    {
        foreach (var d in devices) Devices.Add(new(d, "Uscita " + d, OutputKind.Speakers, OutputState.Active, Devices.Count == 0));
        Store = new(Folder);
        Mixer = new(this, this, this, Store, () => Now);
        Mixer.Notified += Notices.Add;
    }

    public AppEntry Add(string path)
    {
        var a = AppEntry.From(path);
        Store.Update(s => s with { Apps = [.. s.Apps, a] });
        return a;
    }

    public void Start(int pid, string path, bool shared = false) => Open[pid] = new(AppIdentity.KeyOf(path), path, shared);
    public void Stop(int pid) { Open.Remove(pid); Live.RemoveAll(s => s.Pid == pid); }
    public string Play(int pid, string? device = null, float volume = 1, bool playing = true)
    {
        var id = "s" + ++_next;
        Live.Add(new(id, device ?? Target(pid), pid, playing, volume, false));
        return id;
    }
    private string Target(int pid) => Policy.GetValueOrDefault(Open[pid].Key) is { } p && Devices.Any(d => d.Id == p && d.State == OutputState.Active) ? p : Devices.First(d => d.IsDefault).Id;

    public void SetState(string device, OutputState state)
    {
        int i = Devices.FindIndex(d => d.Id == device);
        Devices[i] = Devices[i] with { State = state };
        if (state != OutputState.Active) Reroute(Live.Where(s => s.DeviceId == device).ToList());
        // Come Windows 11 25H2: al ritorno dell'uscita l'audio in corso non si sposta da solo.
    }

    private void Reroute(List<AudioSession> moving) { foreach (var s in moving) { Live.Remove(s); Play(s.Pid, null, 1, s.Playing); } }

    public AppView View(AppEntry a) => Mixer.Tick().Apps.Single(v => v.Entry.Id == a.Id);
    public AppView After(AppEntry a, int ms) { Now += ms; return View(a); }

    // Backend
    public IReadOnlyList<OutputDevice> Outputs() => [.. Devices];
    public IReadOnlyList<AudioSession> Sessions() => [.. Live];
    public int Apply(IReadOnlySet<string> ids, float? volume, bool? muted)
    {
        int n = 0;
        for (int i = 0; i < Live.Count; i++) if (ids.Contains(Live[i].InstanceId)) { Live[i] = Live[i] with { Volume = volume ?? Live[i].Volume, Muted = muted ?? Live[i].Muted }; n++; }
        return n;
    }

    // Router: come Windows, vale per tutti i processi dello stesso eseguibile
    public void Assign(int pid, string? device)
    {
        if (Unavailable is not null) throw new RoutingException(Unavailable);
        if (Ignore) return;
        if (device is not null && device == Refuse) throw new RoutingException("Non pronta");
        var key = Open[pid].Key;
        Policy[key] = device;
        Reroute(Live.Where(s => Open[s.Pid].Key == key && s.Playing && !Stuck.Contains(s.Pid) && s.DeviceId != Target(s.Pid)).ToList());
    }
    public string? Assigned(int pid) => Policy.GetValueOrDefault(Open[pid].Key) is { } p && Devices.Any(d => d.Id == p && d.State == OutputState.Active) ? p : null;

    // Processi
    public AppProcess? Of(int pid) => Open.GetValueOrDefault(pid);
    public IReadOnlyList<int> Running(string key, string file) => [.. Open.Where(p => p.Value.Key == key && !p.Value.Shared).Select(p => p.Key)];

    public void Dispose() { Store.Dispose(); Directory.Delete(Folder, true); }
}

internal sealed class FakeHotkeys : IHotkeyRegistrar
{
    public readonly Dictionary<int, Hotkey> Registered = [];
    public readonly HashSet<Hotkey> Taken = [];
    public int Register(int id, Hotkey key) { if (Taken.Contains(key) || Registered.ContainsValue(key)) return 1409; Registered[id] = key; return 0; }
    public void Unregister(int id) => Registered.Remove(id);
}
