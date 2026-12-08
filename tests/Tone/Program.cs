using System.Globalization;
using System.Runtime.InteropServices;
using JSoundManager.Audio;

// Tone --freq 18500 --amp 0.02 [--mode wave|wasapi] [--sessions 2] [--delay 3000]
// Comandi da standard input: pause, play, quit. Se chi l'ha avviato si chiude, si chiude anche Tone.
// auto:   flusso WASAPI con instradamento automatico; è Windows a spostarlo.
// wave:   waveOut alimentato di continuo, come molti programmi meno recenti.
// wasapi: apre l'uscita una volta e ci resta. È il caso delle app che cambiano solo alla riapertura dell'audio.

string Arg(string name, string fallback) { int i = Array.IndexOf(args, "--" + name); return i < 0 ? fallback : args[i + 1]; }
double freq = double.Parse(Arg("freq", "18500"), CultureInfo.InvariantCulture), amp = double.Parse(Arg("amp", "0.02"), CultureInfo.InvariantCulture);
Thread.Sleep(int.Parse(Arg("delay", "0")));

var players = new List<IPlayer>();
for (int i = 0; i < int.Parse(Arg("sessions", "1")); i++) players.Add(Arg("mode", "auto") is var mode && mode == "wave" ? new WavePlayer(freq, amp) : new WasapiPlayer(freq, amp, mode == "auto"));
while (Console.In.ReadLine() is { } line && line != "quit")
    foreach (var p in players) if (line == "pause") p.Pause(); else if (line == "play") p.Play();

internal interface IPlayer { void Pause(); void Play(); }

internal sealed unsafe class WavePlayer : IPlayer
{
    private const int Rate = 48000, Frames = 2400;
    private readonly nint _wave;
    public WavePlayer(double freq, double amp)
    {
        var format = new WaveFormat { Tag = 1, Channels = 2, Rate = Rate, BytesPerSecond = Rate * 4, Align = 4, Bits = 16 };
        if (waveOutOpen(out _wave, -1, ref format, 0, 0, 0) is var e && e != 0) throw new InvalidOperationException("waveOutOpen " + e);
        new Thread(() =>
        {
            var headers = new nint[4];
            long t = 0;
            for (int i = 0; ; i = (i + 1) % headers.Length)
            {
                var h = (WaveHeader*)headers[i];
                if (h == null)
                {
                    headers[i] = (nint)(h = (WaveHeader*)Marshal.AllocHGlobal(sizeof(WaveHeader)));
                    *h = new() { Data = Marshal.AllocHGlobal(Frames * 4), Length = Frames * 4 };
                    waveOutPrepareHeader(_wave, h, sizeof(WaveHeader));
                }
                else while ((h->Flags & 1) == 0) Thread.Sleep(5);
                var data = (short*)h->Data;
                for (int f = 0; f < Frames; f++, t++) data[2 * f] = data[2 * f + 1] = (short)(amp * 32767 * Math.Sin(2 * Math.PI * freq * t / Rate));
                waveOutWrite(_wave, h, sizeof(WaveHeader));
            }
        }) { IsBackground = true }.Start();
    }
    public void Pause() => waveOutPause(_wave);
    public void Play() => waveOutRestart(_wave);

    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct WaveFormat { public short Tag, Channels; public int Rate, BytesPerSecond; public short Align, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct WaveHeader { public nint Data; public int Length, Recorded; public nint User; public uint Flags, Loops; public nint Next, Reserved; }
    [DllImport("winmm.dll")] private static extern int waveOutOpen(out nint wave, int device, ref WaveFormat f, nint callback, nint instance, int flags);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(nint wave, WaveHeader* h, int size);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(nint wave, WaveHeader* h, int size);
    [DllImport("winmm.dll")] private static extern int waveOutPause(nint wave);
    [DllImport("winmm.dll")] private static extern int waveOutRestart(nint wave);
}

internal sealed unsafe class WasapiPlayer : IPlayer
{
    private volatile bool _paused;
    public WasapiPlayer(double freq, double amp, bool auto) => new Thread(() =>
    {
        bool running = false;
        var iid = typeof(IAudioClient).GUID;
        object o;
        if (auto) o = AutoRouted.Open();
        else
        {
            Com.Enumerator().GetDefaultAudioEndpoint(0, 1, out var device);
            device.Activate(ref iid, 23, 0, out o);
        }
        var client = (IAudioClient)o;
        client.GetMixFormat(out var format);
        int channels = ((short*)format)[1], rate = ((int*)format)[1];
        var session = Guid.NewGuid(); // una sessione separata per ogni flusso
        Marshal.ThrowExceptionForHR(client.Initialize(0, 0, 2_000_000, 0, format, ref session));
        client.GetBufferSize(out uint size);
        iid = typeof(IAudioRenderClient).GUID;
        client.GetService(ref iid, out o);
        var render = (IAudioRenderClient)o;
        long t = 0;
        while (true)
        {
            if (_paused == running) { if (_paused) client.Stop(); else client.Start(); running = !_paused; }
            if (running)
            {
                if (client.GetCurrentPadding(out uint used) < 0) return;
                uint free = size - used;
                if (free > 0 && render.GetBuffer(free, out var p) >= 0)
                {
                    var f = (float*)p;
                    for (uint i = 0; i < free; i++, t++)
                        for (int c = 0; c < channels; c++) *f++ = c < 2 ? (float)(amp * Math.Sin(2 * Math.PI * freq * t / rate)) : 0;
                    render.ReleaseBuffer(free, 0);
                }
            }
            Thread.Sleep(30);
        }
    }) { IsBackground = true }.Start();
    public void Pause() => _paused = true;
    public void Play() => _paused = false;
}
