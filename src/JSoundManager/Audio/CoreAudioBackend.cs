using System.Runtime.InteropServices;

namespace JSoundManager.Audio;

/// <summary>Windows Core Audio. Va usato da un solo thread MTA; gli avvisi sui dispositivi arrivano invece da thread di sistema.</summary>
public sealed class CoreAudioBackend : IAudioBackend, IDisposable
{
    private static Guid _context = new("3f0a3a64-0b0c-4c86-9a1c-4a534f554e44");
    private static PropertyKey _name = new("a45c254e-df1c-4efd-8020-67d146a850e0", 14);       // PKEY_Device_FriendlyName
    private static PropertyKey _formFactor = new("1da5d803-d492-4edd-8c23-e0c0ffee7f0e", 0);  // PKEY_AudioEndpoint_FormFactor

    private readonly IMMDeviceEnumerator _enumerator = Com.Enumerator();
    private readonly Watcher _watcher;
    private List<OutputDevice> _outputs = [];
    private int _stale = 1;

    /// <summary>Un dispositivo è comparso, sparito o cambiato, o è cambiata l'uscita predefinita.</summary>
    public event Action? DevicesChanged;

    public CoreAudioBackend()
    {
        _watcher = new(() => { Volatile.Write(ref _stale, 1); DevicesChanged?.Invoke(); });
        _enumerator.RegisterEndpointNotificationCallback(_watcher);
    }

    public IReadOnlyList<OutputDevice> Outputs()
    {
        // Il segno si toglie prima di leggere: un avviso arrivato durante la lettura ne provoca un'altra.
        if (Interlocked.Exchange(ref _stale, 0) == 0) return _outputs;
        var list = new List<OutputDevice>();
        var def = DefaultOutput();
        if (_enumerator.EnumAudioEndpoints(0, 0xF, out var all) != 0) { _stale = 1; return _outputs; }
        try
        {
            all.GetCount(out uint n);
            for (uint i = 0; i < n; i++)
            {
                if (all.Item(i, out var d) != 0) continue;
                try
                {
                    if (d.GetId(out var id) != 0 || d.GetState(out int state) != 0) continue;
                    var (name, kind) = Describe(d);
                    list.Add(new(id, name, kind, (OutputState)state, id == def));
                }
                finally { Com.Release(d); }
            }
        }
        finally { Com.Release(all); }
        return _outputs = list;
    }

    /// <summary>Uscita predefinita per un ruolo: 0 console, 1 multimedia, 2 comunicazioni.</summary>
    public string? DefaultOutput(int role = 1)
    {
        if (_enumerator.GetDefaultAudioEndpoint(0, role, out var d) != 0) return null;
        try { return d.GetId(out var id) == 0 ? id : null; } finally { Com.Release(d); }
    }

    public IReadOnlyList<AudioSession> Sessions()
    {
        var list = new List<AudioSession>();
        Visit((id, device, pid, playing, v) =>
        {
            if (v.GetMasterVolume(out float level) == 0 && v.GetMute(out bool mute) == 0) list.Add(new(id, device, pid, playing, level, mute));
        });
        return list;
    }

    public int Apply(IReadOnlySet<string> instanceIds, float? volume, bool? muted)
    {
        int done = 0;
        if (instanceIds.Count == 0) return 0;
        Visit((id, _, _, _, v) =>
        {
            if (!instanceIds.Contains(id)) return;
            int hr = 0;
            if (volume is { } x) hr = v.SetMasterVolume(Math.Clamp(x, 0, 1), ref _context);
            if (muted is { } m && hr >= 0) hr = v.SetMute(m, ref _context);
            if (hr >= 0) done++;
        });
        return done;
    }

    private void Visit(Action<string, string, int, bool, ISimpleAudioVolume> f)
    {
        if (_enumerator.EnumAudioEndpoints(0, 1, out var active) != 0) return;
        try
        {
            active.GetCount(out uint n);
            for (uint i = 0; i < n; i++)
            {
                if (active.Item(i, out var d) != 0) continue;
                // Un dispositivo può sparire a metà lettura: si salta e le altre uscite restano valide.
                try { Visit(d, f); } catch (COMException) { } finally { Com.Release(d); }
            }
        }
        finally { Com.Release(active); }
    }

    private static void Visit(IMMDevice device, Action<string, string, int, bool, ISimpleAudioVolume> f)
    {
        if (device.GetId(out var deviceId) != 0) return;
        // Il manager va riaperto ogni volta: uno conservato può non elencare le sessioni nate dopo.
        var iid = typeof(IAudioSessionManager2).GUID;
        if (device.Activate(ref iid, 23, 0, out var manager) != 0) return;
        IAudioSessionEnumerator? sessions = null;
        try
        {
            if (((IAudioSessionManager2)manager).GetSessionEnumerator(out sessions) != 0) return;
            sessions.GetCount(out int count);
            for (int s = 0; s < count; s++)
            {
                if (sessions.GetSession(s, out var session) != 0) continue;
                try
                {
                    var c = (IAudioSessionControl2)session;
                    if (c.GetState(out int state) != 0 || state == 2 || c.IsSystemSoundsSession() == 0) continue;
                    if (c.GetProcessId(out uint pid) < 0 || pid == 0 || c.GetSessionInstanceIdentifier(out var id) != 0) continue;
                    f(id, deviceId, (int)pid, state == 1, (ISimpleAudioVolume)session);
                }
                finally { Com.Release(session); }
            }
        }
        finally { Com.Release(sessions); Com.Release(manager); }
    }

    private static (string, OutputKind) Describe(IMMDevice d)
    {
        string name = Core.L.T("Uscita audio", "Audio output");
        var kind = OutputKind.Other;
        if (d.OpenPropertyStore(0, out var store) != 0) return (name, kind);
        try
        {
            if (store.GetValue(ref _name, out var v) == 0)
            {
                if (v.Type == 31 && Marshal.PtrToStringUni(v.Pointer) is { Length: > 0 } s) name = s;
                Com.PropVariantClear(ref v);
            }
            if (store.GetValue(ref _formFactor, out v) == 0)
            {
                if (v.Type == 19)
                    kind = (int)v.Pointer switch
                    {
                        1 => OutputKind.Speakers, 2 => OutputKind.Line, 3 => OutputKind.Headphones, 5 or 6 => OutputKind.Headset,
                        7 or 8 => OutputKind.Digital, 9 => OutputKind.Display, _ => OutputKind.Other,
                    };
                Com.PropVariantClear(ref v);
            }
        }
        finally { Com.Release(store); }
        return (name, kind);
    }

    public void Dispose()
    {
        _enumerator.UnregisterEndpointNotificationCallback(_watcher);
        Com.Release(_enumerator);
    }

    private sealed class Watcher(Action changed) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string id, int state) { changed(); return 0; }
        public int OnDeviceAdded(string id) { changed(); return 0; }
        public int OnDeviceRemoved(string id) { changed(); return 0; }
        public int OnDefaultDeviceChanged(int flow, int role, string? id) { if (flow == 0) changed(); return 0; }
        // Arriva a raffica anche per proprietà che non mostriamo: interessa solo il nome.
        public int OnPropertyValueChanged(string id, PropertyKey key) { if (key.Id == _name.Id) changed(); return 0; }
    }
}
