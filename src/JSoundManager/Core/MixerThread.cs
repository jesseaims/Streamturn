using System.Collections.Concurrent;
using JSoundManager.Audio;

namespace JSoundManager.Core;

/// <summary>Fa girare il Mixer su un thread dedicato: l'interfaccia non aspetta mai Windows.</summary>
public sealed class MixerThread : IDisposable
{
    private readonly BlockingCollection<Action<Mixer>> _work = [];
    private readonly ConcurrentDictionary<Guid, float> _volumes = new();
    private readonly Thread _thread;
    private readonly SettingsStore _store;
    private volatile bool _watched;

    public event Action<Snapshot>? Updated;
    public event Action<Notice>? Notified;
    public event Action<string>? Failed;

    /// <summary>La finestra è visibile: aggiorna più spesso.</summary>
    public bool Watched { get => _watched; set { _watched = value; Refresh(); } }
    public string? RoutingUnavailable { get; private set; }

    public MixerThread(SettingsStore store)
    {
        _store = store;
        _thread = new(Run) { IsBackground = true, Name = "Audio" };
        _thread.SetApartmentState(ApartmentState.MTA);
    }

    public void Start() => _thread.Start();
    public void Post(Action<Mixer> command) { try { _work.Add(command); } catch (InvalidOperationException) { } } // in chiusura
    public void Refresh() => Post(_ => { });

    /// <summary>Durante il trascinamento conta solo l'ultimo valore.</summary>
    public void SetVolume(Guid app, float volume)
    {
        _volumes[app] = volume;
        Post(m => { if (_volumes.TryRemove(app, out float v)) m.SetVolume(app, v); });
    }

    private void Run()
    {
        CoreAudioBackend audio;
        try { audio = new(); }
        catch (Exception ex) { Failed?.Invoke(L.T("Il servizio audio di Windows non risponde: ", "The Windows audio service is not responding: ") + ex.Message); return; }
        using var _ = audio;
        audio.DevicesChanged += Refresh;
        var mixer = new Mixer(audio, new PolicyConfigRouter(), new Processes(), _store);
        mixer.Notified += n => Notified?.Invoke(n);
        RoutingUnavailable = mixer.RoutingUnavailable;
        string? failure = null;
        while (!_work.IsCompleted)
        {
            try
            {
                Updated?.Invoke(mixer.Tick());
                failure = null;
                if (!_work.TryTake(out var command, mixer.Busy ? 40 : _watched ? 350 : 1000)) continue;
                do command(mixer); while (_work.TryTake(out command));
            }
            catch (Exception ex)
            {
                // Per esempio il servizio Audio riavviato: si segnala una volta e si riprova.
                if (failure != ex.Message) Failed?.Invoke(L.T("Errore audio: ", "Audio error: ") + (failure = ex.Message));
                Thread.Sleep(1000);
            }
        }
        audio.DevicesChanged -= Refresh;
    }

    public void Dispose()
    {
        _work.CompleteAdding();
        if (_thread.IsAlive) _thread.Join(2000);
    }
}
