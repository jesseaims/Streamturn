using System.Diagnostics;
using System.Globalization;
using System.IO;
using Streamturn.Audio;

namespace Prova;

// Prova.exe <cartella con Tone.exe>                        solo il livello audio
// Prova.exe browser <copia di chrome.exe>                  un browser Chromium
// Prova.exe <cartella con Tone.exe> <Streamturn.exe>    l'app vera; prende il primo piano per circa due minuti
// Prova.exe <cartella con Tone.exe> <Streamturn.exe> <JSoundManager.exe 1.1.0>    aggiornamento da JSound Manager
// Due copie di Tone in cartelle diverse fanno la parte di due app. I toni sono molto bassi e sopra i 18 kHz.
internal static class Program
{
    private static readonly CoreAudioBackend Audio = new();
    private static readonly PolicyConfigRouter Router = new();
    private static int _failed;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine($"Windows {Environment.OSVersion.Version}; router: {Router.Unavailable ?? "disponibile"}");
        foreach (var d in Audio.Outputs().Where(d => d.State == OutputState.Active)) Console.WriteLine($"{(d.IsDefault ? "*" : " ")} {d.Kind,-10} {d.Name}");
        if (args.Length == 1) { Run(args[0]); Scope(args[0]); Absent(args[0]); }
        if (args.Length == 2 && args[0] == "browser") Browser.Run(Path.GetFullPath(args[1]), Audio, Router, Check);
        else if (args.Length == 3)
            try { new EndToEnd(Path.GetFullPath(args[1]), args[0], Audio, Router, Check).Upgrade(Path.GetFullPath(args[2])); }
            catch (Exception ex) { Check("Interrotta: " + ex, false); }
        else if (args.Length == 2)
            try { new EndToEnd(Path.GetFullPath(args[1]), args[0], Audio, Router, Check).Run(); }
            catch (Exception ex) { Check("Interrotta: " + ex, false); }
        Console.WriteLine(_failed == 0 ? "\nTutto riuscito" : $"\n{_failed} verifiche non riuscite");
        return _failed;
    }

    private static void Run(string tone)
    {
        var first = Audio.Outputs().First(d => d.IsDefault);
        var second = Audio.Outputs().First(d => d.State == OutputState.Active && d.Kind == OutputKind.Display && !d.IsDefault);
        string[] defaults = [Audio.DefaultOutput(0)!, Audio.DefaultOutput(1)!, Audio.DefaultOutput(2)!];
        Console.WriteLine($"\nUscite: 1 = {first.Name}, 2 = {second.Name}");
        using var a = new ToneApp(tone, "A", 18500);
        using var b = new ToneApp(tone, "B", 19500);
        using var c = new ToneApp(tone, "C", 17500, "--mode wasapi --sessions 2");
        ToneApp[] apps = [a, b, c];
        var freqs = apps.Select(x => x.Freq).ToArray();
        Thread.Sleep(1500);

        bool[][] Heard() => [.. new[] { first, second }.Select(d => Loopback.Measure(d.Id, freqs).Select(v => v > ToneApp.Amp * 0.05).ToArray())];
        void Expect(string what, string on1, string on2)
        {
            var h = Heard();
            string s1 = string.Concat("ABC".Where((_, i) => h[0][i])), s2 = string.Concat("ABC".Where((_, i) => h[1][i]));
            Check($"{what}: su 1 si sente [{s1}], su 2 [{s2}]", s1 == on1 && s2 == on2);
            Check("  uscite predefinite invariate", defaults.SequenceEqual([Audio.DefaultOutput(0)!, Audio.DefaultOutput(1)!, Audio.DefaultOutput(2)!]));
        }

        try
        {
            // Windows ricorda il volume di ogni app su ogni uscita: si parte sempre dal 100%.
            Audio.Apply(Audio.Sessions().Where(s => apps.Any(x => x.Pid == s.Pid)).Select(s => s.InstanceId).ToHashSet(), 1, false);
            Expect("Partenza", "ABC", "");
            var w = Stopwatch.StartNew();
            Router.Assign(a.Pid, second.Id);
            while (w.ElapsedMilliseconds < 4000 && !Audio.Sessions().Any(s => s.Pid == a.Pid && s.Playing && s.DeviceId == second.Id)) Thread.Sleep(20);
            Console.WriteLine($"  sessione di A attiva sulla nuova uscita dopo {w.ElapsedMilliseconds} ms; assegnata = {Router.Assigned(a.Pid) == second.Id}; B assegnata = {Router.Assigned(b.Pid) ?? "nessuna"}");
            Thread.Sleep(500);
            Dump(apps);
            Expect("A sull'uscita 2", "BC", "A");
            Router.Assign(b.Pid, second.Id); Router.Assign(a.Pid, first.Id);
            Thread.Sleep(1500);
            Expect("A torna su 1, B va su 2", "AC", "B");
            Router.Assign(c.Pid, second.Id);
            Thread.Sleep(2000);
            Dump(apps);
            Console.WriteLine("  C apre l'uscita una volta sola (WASAPI):");
            Expect("C assegnata a 2 ma non riapre l'audio", "AC", "B");

            // Muto e volume, separati dal routing
            HashSet<string> Of(ToneApp x) => [.. Audio.Sessions().Where(s => s.Pid == x.Pid).Select(s => s.InstanceId)];
            var levels = Audio.Sessions().Where(s => s.Pid == a.Pid).Select(s => s.Volume).ToList();
            Audio.Apply(Of(a), null, true); Thread.Sleep(300);
            Expect("Muto solo su A", "C", "B");
            Check("  volume di A conservato sotto il muto", levels.SequenceEqual(Audio.Sessions().Where(s => s.Pid == a.Pid).Select(s => s.Volume)));
            Audio.Apply(Of(a), null, false); Thread.Sleep(300);
            Audio.Apply(Of(a), 1, null); Thread.Sleep(300);
            double before = Loopback.Measure(first.Id, freqs)[0], other = Loopback.Measure(second.Id, freqs)[1];
            Audio.Apply(Of(a), 0.25f, null); Thread.Sleep(300);
            double after = Loopback.Measure(first.Id, freqs)[0], otherAfter = Loopback.Measure(second.Id, freqs)[1];
            Check($"Volume di A al 25%: ampiezza {before:0.00000} → {after:0.00000}; B {other:0.00000} → {otherAfter:0.00000}", after < before * 0.6 && Math.Abs(other - otherAfter) < other * 0.1);

            // Pausa: cosa succede a un flusso fermo
            b.Send("pause"); Thread.Sleep(500); Router.Assign(b.Pid, first.Id); Thread.Sleep(1000);
            Console.WriteLine("  B in pausa e assegnata a 1:"); Dump([b]);
            b.Send("play"); Thread.Sleep(1200); Dump([b]);
            Expect("B ripresa dopo il cambio in pausa", "ABC", "");
        }
        finally { foreach (var x in apps) x.Forget(Router); }
    }

    /// <summary>L'assegnazione vale per il processo o per l'eseguibile?</summary>
    private static void Scope(string tone)
    {
        Console.WriteLine("\nDue processi dello stesso eseguibile, più uno con lo stesso nome in un'altra cartella");
        var second = Audio.Outputs().First(d => d.State == OutputState.Active && d.Kind == OutputKind.Display && !d.IsDefault);
        using var other = new ToneApp(tone, "B", 19500);
        using var one = new ToneApp(tone, "A", 18500);
        using var two = new ToneApp(tone, "A", 17500, copy: false);
        Thread.Sleep(1500);
        try
        {
            Router.Assign(one.Pid, second.Id);
            Thread.Sleep(1000);
            Dump([one, two, other]);
            Check("L'assegnazione vale per ogni processo dello stesso eseguibile", Router.Assigned(two.Pid) == second.Id);
            Check("Non tocca un eseguibile omonimo in un'altra cartella", Router.Assigned(other.Pid) is null);
        }
        finally { one.Forget(Router); two.Forget(Router); other.Forget(Router); }
        Check("Assegnazione tolta", Router.Assigned(one.Pid) is null);
    }

    /// <summary>Che cosa fa Windows, senza Streamturn, quando l'uscita assegnata sparisce e torna.</summary>
    private static void Absent(string tone)
    {
        Console.WriteLine("\nUscita assegnata che sparisce e torna (solo Windows)");
        var second = Audio.Outputs().First(d => d.State == OutputState.Active && d.Kind == OutputKind.Display && !d.IsDefault);
        using var a = new ToneApp(tone, "A", 18500);
        Thread.Sleep(1000);
        void Show(string when)
        {
            var where = string.Join(", ", Audio.Sessions().Where(s => s.Pid == a.Pid && s.Playing).Select(s => s.DeviceId == second.Id ? "2" : "1"));
            Console.WriteLine($"    {when}: suona su [{where}], assegnata = {(Router.Assigned(a.Pid) is { } id ? id == second.Id ? "2" : id : "nessuna")}");
        }
        try
        {
            Router.Assign(a.Pid, second.Id); Thread.Sleep(1000); Show("assegnata a 2");
            Endpoint.SetVisible(second.Id, false);
            foreach (int ms in new[] { 500, 2000 }) { Thread.Sleep(ms); Show($"disattivata da {ms} ms"); }
            Endpoint.SetVisible(second.Id, true);
            foreach (int ms in new[] { 500, 2000, 4000 }) { Thread.Sleep(ms); Show($"riattivata, dopo altri {ms} ms"); }
        }
        finally { Endpoint.SetVisible(second.Id, true); a.Forget(Router); }
    }

    private static void Dump(IEnumerable<ToneApp> apps)
    {
        foreach (var x in apps) foreach (var s in Audio.Sessions().Where(s => s.Pid == x.Pid))
            Console.WriteLine($"    {x.Name} su {Audio.Outputs().First(d => d.Id == s.DeviceId).Name}: suona={s.Playing} vol={s.Volume:0.00} muto={s.Muted}");
    }

    private static void Check(string what, bool ok) { if (!ok) _failed++; Console.WriteLine($"{(ok ? "OK " : "NO ")} {what}"); }
}

internal sealed class ToneApp : IDisposable
{
    public const double Amp = 0.006;
    private readonly Process _p;
    public string Name { get; }
    public double Freq { get; }
    public int Pid => _p.Id;
    public string Path { get; }

    public ToneApp(string source, string name, double freq, string extra = "", bool copy = true)
    {
        (Name, Freq) = (name, freq);
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Streamturn.Prova", name);
        Directory.CreateDirectory(dir);
        if (copy) foreach (var f in Directory.GetFiles(source)) File.Copy(f, System.IO.Path.Combine(dir, System.IO.Path.GetFileName(f)), true);
        _p = Process.Start(new ProcessStartInfo(Path = System.IO.Path.Combine(dir, "Tone.exe"), $"--freq {freq.ToString(CultureInfo.InvariantCulture)} --amp {Amp.ToString(CultureInfo.InvariantCulture)} {extra}") { RedirectStandardInput = true, UseShellExecute = false })!;
    }

    public void Send(string command) { _p.StandardInput.WriteLine(command); _p.StandardInput.Flush(); }
    /// <summary>Toglie l'assegnazione dal registro di Windows: le app di prova non devono lasciare tracce.</summary>
    public void Forget(IAppRouter router) { try { router.Assign(Pid, null); } catch (RoutingException) { } }
    public void Dispose() { if (!_p.HasExited) _p.Kill(); _p.WaitForExit(); }
}
