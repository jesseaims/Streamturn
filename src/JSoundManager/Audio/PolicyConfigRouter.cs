using System.Runtime.InteropServices;

using JSoundManager.Core;

namespace JSoundManager.Audio;

/// <summary>
/// Meccanismo NON documentato: la factory WinRT interna Windows.Media.Internal.AudioPolicyConfig, che gestisce la
/// stessa scelta di «Mixer volume» nelle Impostazioni di Windows. L'interfaccia ha cambiato identificativo fra le
/// versioni di Windows, ma non la posizione dei metodi. Un esito positivo significa soltanto che Windows ha
/// registrato la scelta: che l'audio si sia spostato va verificato guardando le sessioni.
/// </summary>
public sealed unsafe class PolicyConfigRouter : IAppRouter
{
    private static readonly Guid Current = new("ab3d4648-e242-459f-b02f-541c70306324");  // Windows 10 21H2 e successivi, Windows 11
    private static readonly Guid Earlier = new("2a59116d-6c4f-45e0-a74f-707e3fef9258");  // Windows 10 da 1803 a 21H1

    // Tre metodi di IUnknown, tre di IInspectable e diciannove che non usiamo.
    private const int SetSlot = 25, GetSlot = 26;
    private const int Render = 0;
    private static readonly int[] Roles = [0, 1]; // console e multimedia

    private const string Prefix = @"\\?\SWD#MMDEVAPI#", Suffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";

    private readonly nint _factory;
    /// <summary>Si traduce quando lo si legge: la lingua può cambiare dopo l'avvio.</summary>
    public string? Unavailable => _missing is { } code ? L.T("Questa versione di Windows non permette di cambiare uscita alle singole app", "This version of Windows does not allow changing the output of individual apps") + code : null;
    private string? _missing;

    public PolicyConfigRouter()
    {
        const string name = "Windows.Media.Internal.AudioPolicyConfig";
        nint text = 0;
        try
        {
            Marshal.ThrowExceptionForHR(WindowsCreateString(name, name.Length, out text));
            int hr = 0;
            foreach (var id in new[] { Current, Earlier })
            {
                var iid = id;
                hr = RoGetActivationFactory(text, ref iid, out _factory);
                if (hr >= 0 && _factory != 0) return;
            }
            _factory = 0;
            _missing = $" (0x{hr:X8})";
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or COMException)
        {
            _missing = "";
        }
        finally { if (text != 0) WindowsDeleteString(text); }
    }

    public void Assign(int pid, string? deviceId)
    {
        Ready();
        nint text = 0;
        if (deviceId is not null)
        {
            var full = Prefix + deviceId + Suffix;
            Check(WindowsCreateString(full, full.Length, out text), L.T("Windows non ha accettato il dispositivo", "Windows did not accept the device"));
        }
        try
        {
            var set = (delegate* unmanaged[Stdcall]<nint, uint, int, int, nint, int>)(*(void***)_factory)[SetSlot];
            foreach (int role in Roles) Check(set(_factory, (uint)pid, Render, role, text), L.T("Windows ha rifiutato il cambio di uscita", "Windows refused the output change"));
        }
        finally { if (text != 0) WindowsDeleteString(text); }
    }

    public string? Assigned(int pid)
    {
        Ready();
        nint text = 0;
        var get = (delegate* unmanaged[Stdcall]<nint, uint, int, int, nint*, int>)(*(void***)_factory)[GetSlot];
        Check(get(_factory, (uint)pid, Render, 1, &text), L.T("Windows non comunica l'uscita assegnata all'app", "Windows does not report the output assigned to the app"));
        if (text == 0) return null;
        try
        {
            var full = new string(WindowsGetStringRawBuffer(text, out uint length), 0, (int)length);
            if (full.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) full = full[Prefix.Length..];
            if (full.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)) full = full[..^Suffix.Length];
            return full.Length == 0 ? null : full;
        }
        finally { WindowsDeleteString(text); }
    }

    private void Ready() { if (Unavailable is { } why) throw new RoutingException(why); }
    private static void Check(int hr, string message) { if (hr < 0) throw new RoutingException(message, hr); }

    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, int length, out nint hstring);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint hstring);
    [DllImport("combase.dll")] private static extern char* WindowsGetStringRawBuffer(nint hstring, out uint length);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint name, ref Guid iid, out nint factory);
}
