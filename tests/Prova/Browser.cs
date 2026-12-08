using System.Diagnostics;
using System.IO;
using JSoundManager.Audio;
using JSoundManager.Core;

namespace Prova;

/// <summary>Un browser Chromium vero, con due finestre che suonano, gestito dalla logica di JSound. Usa una copia del browser e un profilo vuoto.</summary>
internal static class Browser
{
    public static void Run(string exe, CoreAudioBackend audio, PolicyConfigRouter router, Action<string, bool> check)
    {
        var two = audio.Outputs().First(d => d.State == OutputState.Active && d.Kind == OutputKind.Display && !d.IsDefault);
        var one = audio.Outputs().First(d => d.IsDefault);
        var dir = Path.Combine(Path.GetTempPath(), "JSoundManager.Prova", "browser-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        var processes = new Processes();
        double[] freqs = [18500, 19500];
        using var store = new SettingsStore(Path.Combine(dir, "data"));
        var mixer = new Mixer(audio, router, processes, store);
        mixer.Notified += n => Console.WriteLine($"    esito: {n.Kind}, {n.Text}");
        var app = AppEntry.From(exe);
        store.Update(s => s with { Apps = [app] });
        string Others() => string.Join("; ", audio.Sessions().Where(s => s.Pid != Environment.ProcessId && processes.Of(s.Pid)?.Key != app.Key).Select(s => $"{processes.Of(s.Pid)?.Path}|{s.DeviceId}|{s.Volume:0.00}|{s.Muted}").Distinct().Order());
        var before = Others();
        Process? root = null;
        foreach (var f in freqs)
        {
            var page = Path.Combine(dir, $"tono{f}.html");
            File.WriteAllText(page, $"<title>Tono {f}</title><p>Prova audio di JSound Manager<script>const c=new AudioContext(),o=c.createOscillator(),g=c.createGain();o.frequency.value={f};g.gain.value={ToneApp.Amp.ToString(System.Globalization.CultureInfo.InvariantCulture)};o.connect(g).connect(c.destination);o.start()</script>");
            var p = Process.Start(exe, $"--user-data-dir=\"{dir}/profilo\" --no-first-run --no-default-browser-check --autoplay-policy=no-user-gesture-required --window-size=420,300 --app=\"{new Uri(page)}\"");
            root ??= p;
            Thread.Sleep(4000);
        }
        AppView Wait(int ms) { AppView v = null!; for (var w = Stopwatch.StartNew(); w.ElapsedMilliseconds < ms; Thread.Sleep(50)) v = mixer.Tick().Apps[0]; return v; }
        string Heard() => string.Join(" ", new[] { one, two }.Select((d, i) => $"{i + 1}:[{string.Join(",", freqs.Zip(Loopback.Measure(d.Id, freqs)).Where(x => x.Second > ToneApp.Amp * 0.05).Select(x => x.First))}]"));
        try
        {
            var v = Wait(1500);
            Console.WriteLine($"    {app.Name}: {processes.Running(app.Key, exe).Count} processi, {audio.Sessions().Count(s => processes.Of(s.Pid)?.Key == app.Key)} sessioni, stato {v.State}; si sente {Heard()}");
            check("Entrambe le finestre suonano nella stessa riga", v.State == AppState.Playing && Heard() == "1:[18500,19500] 2:[]");
            mixer.Route(app.Id, two.Id);
            v = Wait(3500);
            Console.WriteLine($"    dopo il cambio: si sente {Heard()}; JSound mostra in uso {string.Join(",", v.On.Select(d => d == two.Id ? "2" : "1"))}, in attesa {v.Waiting is not null}");
            check("JSound mostra ciò che si sente davvero", Heard() == (v.On.SequenceEqual([two.Id]) ? "1:[] 2:[18500,19500]" : "1:[18500,19500] 2:[]"));
            mixer.ToggleMute(app.Id);
            Thread.Sleep(500);
            check("Mute: tacciono entrambe le finestre", Heard() == "1:[] 2:[]");
            mixer.ToggleMute(app.Id);
            mixer.SetVolume(app.Id, 1);
            check("Le altre app non sono cambiate", before == Others());
            if (before != Others()) Console.WriteLine($"    prima: {before}\n    dopo:  {Others()}");
        }
        finally
        {
            foreach (int pid in processes.Running(app.Key, exe)) try { router.Assign(pid, null); break; } catch (RoutingException) { }
            foreach (int pid in processes.Running(app.Key, exe)) try { Process.GetProcessById(pid).Kill(); } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        Console.WriteLine("\n  App che usano WebView2 adesso (sola lettura)");
        foreach (var g in Process.GetProcessesByName("msedgewebview2").GroupBy(p => processes.Of(p.Id))) Console.WriteLine($"    {g.Count()} processi → {g.Key?.Path ?? "app non trovata"}, condivisa = {g.Key?.Shared}");
    }
}
