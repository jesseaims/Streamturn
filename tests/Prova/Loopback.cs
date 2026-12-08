using System.Runtime.InteropServices;
using JSoundManager.Audio;

namespace Prova;

/// <summary>Ascolta ciò che Windows sta davvero mandando a un'uscita (loopback WASAPI) e misura l'ampiezza di ogni tono.</summary>
internal static unsafe class Loopback
{
    public static double[] Measure(string deviceId, double[] freqs, int ms = 400)
    {
        var e = Com.Enumerator();
        if (e.GetDevice(deviceId, out var d) != 0) return new double[freqs.Length];
        var iid = typeof(IAudioClient).GUID;
        if (d.Activate(ref iid, 23, 0, out var o) != 0) return new double[freqs.Length];
        var client = (IAudioClient)o;
        client.GetMixFormat(out var format);
        int channels = ((short*)format)[1], rate = ((int*)format)[1];
        var none = Guid.Empty;
        Marshal.ThrowExceptionForHR(client.Initialize(0, 0x20000, 10_000_000, 0, format, ref none));
        iid = typeof(IAudioCaptureClient).GUID;
        Marshal.ThrowExceptionForHR(client.GetService(ref iid, out o));
        var capture = (IAudioCaptureClient)o;
        var samples = new List<float>();
        client.Start();
        for (long end = Environment.TickCount64 + ms; Environment.TickCount64 < end; Thread.Sleep(10))
            while (capture.GetNextPacketSize(out uint n) == 0 && n > 0)
            {
                if (capture.GetBuffer(out var p, out n, out uint flags, 0, 0) < 0) break;
                for (int i = 0; i < n; i++) samples.Add((flags & 2) != 0 ? 0 : ((float*)p)[i * channels]);
                capture.ReleaseBuffer(n);
            }
        client.Stop();
        Com.Release(capture); Com.Release(client); Com.Release(d); Com.Release(e);
        return freqs.Select(f => Amplitude(samples, f, rate)).ToArray();
    }

    private static double Amplitude(List<float> x, double freq, int rate)
    {
        if (x.Count < rate / 10) return 0; // nessun flusso aperto su quell'uscita
        double re = 0, im = 0, sum = 0;
        for (int i = 0; i < x.Count; i++)
        {
            double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / x.Count), a = 2 * Math.PI * freq * i / rate;
            re += w * x[i] * Math.Cos(a); im += w * x[i] * Math.Sin(a); sum += w;
        }
        return 2 * Math.Sqrt(re * re + im * im) / sum;
    }
}
