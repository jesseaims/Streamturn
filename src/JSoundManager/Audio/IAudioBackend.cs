namespace JSoundManager.Audio;

public enum OutputKind { Other, Speakers, Headphones, Headset, Display, Digital, Line }

/// <summary>Valori di DEVICE_STATE_*.</summary>
public enum OutputState { Active = 1, Disabled = 2, NotPresent = 4, Unplugged = 8 }

public sealed record OutputDevice(string Id, string Name, OutputKind Kind, OutputState State, bool IsDefault = false);

/// <summary>Una sessione audio di Windows. InstanceId la distingue da ogni altra, anche dello stesso processo.</summary>
public sealed record AudioSession(string InstanceId, string DeviceId, int Pid, bool Playing, float Volume, bool Muted);

/// <summary>Dispositivi e sessioni: solo API documentate.</summary>
public interface IAudioBackend
{
    /// <summary>Uscite in qualsiasi stato.</summary>
    IReadOnlyList<OutputDevice> Outputs();
    /// <summary>Sessioni non scadute su tutte le uscite attive, esclusi i suoni di sistema.</summary>
    IReadOnlyList<AudioSession> Sessions();
    /// <summary>Applica volume e muto alle sole sessioni indicate. Restituisce quante ne ha cambiate.</summary>
    int Apply(IReadOnlySet<string> instanceIds, float? volume, bool? muted);
}

/// <summary>
/// Uscita assegnata a una singola app. Windows non offre un'API documentata: tutto ciò che dipende dal
/// meccanismo interno sta dietro questa interfaccia, così si può sostituire senza toccare il resto.
/// </summary>
public interface IAppRouter
{
    /// <summary>Null se il meccanismo è utilizzabile, altrimenti il motivo.</summary>
    string? Unavailable { get; }
    /// <summary>Chiede a Windows di mandare l'app del processo su un'uscita; null = segui la predefinita. Solleva RoutingException.</summary>
    void Assign(int pid, string? deviceId);
    /// <summary>Uscita assegnata, o null se l'app segue la predefinita. Solleva RoutingException.</summary>
    string? Assigned(int pid);
}

public sealed class RoutingException(string message, int hresult = 0) : Exception(hresult == 0 ? message : $"{message} (0x{hresult:X8})");
