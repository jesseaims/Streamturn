using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using Streamturn.Audio;
using Microsoft.Win32;

namespace Prova;

/// <summary>
/// Pilota l'EXE vero come farebbe una persona: clic tramite UI Automation, tasti tramite SendInput. Ogni cambio di uscita si
/// verifica ascoltando le uscite, non leggendo l'interfaccia. Usa preferenze proprie e app di prova, mai quelle dell'utente.
/// </summary>
internal sealed class EndToEnd(string exe, string tone, CoreAudioBackend audio, PolicyConfigRouter router, Action<string, bool> check)
{
    private const int F8 = 0x77, F9 = 0x78, F10 = 0x79, F11 = 0x7A, Ctrl = 0x11, Alt = 0x12, Tab = 0x09, Space = 0x20, Right = 0x27;
    private readonly string _data = Path.Combine(Path.GetTempPath(), "Streamturn.Prova", "data");
    private OutputDevice _one = null!, _two = null!;
    private string[] _defaults = [];
    private Process _app = null!;
    private readonly Dictionary<string, ToneApp> _tones = [];
    /// <summary>Le versioni fino alla 1.1.0 si chiamavano JSound Manager: la prova di aggiornamento le pilota con questi nomi.</summary>
    private string _title = "Streamturn", _trayTitle = "Streamturn.Tray";
    /// <summary>Al posto di HKCU\Software\Microsoft\Windows\CurrentVersion: le prove non toccano mai la vera chiave Run.</summary>
    private const string Reg = @"Software\Streamturn.Prova";

    public void Run()
    {
        _one = audio.Outputs().First(d => d.IsDefault);
        _two = audio.Outputs().First(d => d.State == OutputState.Active && d.Kind == OutputKind.Display && !d.IsDefault);
        _defaults = Defaults();
        Console.WriteLine($"\nProve sull'EXE. 1 = {_one.Name}, 2 = {_two.Name}");
        if (Directory.Exists(_data)) Directory.Delete(_data, true);
        Directory.CreateDirectory(_data);
        Registry.CurrentUser.DeleteSubKeyTree(Reg, false);
        Environment.SetEnvironmentVariable("STREAMTURN_TEST_REGISTRY", Reg);
        // Le prove cercano i comandi per nome, in italiano: senza questo il primo avvio seguirebbe la lingua di Windows.
        File.WriteAllText(Path.Combine(_data, "config.json"), """{ "Apps": [], "Devices": [], "Language": "it" }""");
        _tones["A"] = new(tone, "A", 18500);
        _tones["B"] = new(tone, "B", 19500);
        _tones["C"] = new(tone, "C", 17500, "--mode wasapi --sessions 2");
        Thread.Sleep(1200);
        // Windows ricorda i volumi delle esecuzioni precedenti: si parte dal 100%.
        audio.Apply(audio.Sessions().Where(s => _tones.Values.Any(t => t.Pid == s.Pid)).Select(s => s.InstanceId).ToHashSet(), 1, false);
        using var other = new OtherWindow();
        try
        {
            Section("Aggiunta dalle sessioni attive"); AddApps();
            Section("Impostazioni: uscite"); ChooseOutputs();
            Section("Cambio diretto, muto e volume su due app"); Direct();
            Section("Audio che non segue il cambio, due sessioni"); Sticky();
            Section("Scorciatoie: assegnazione e conflitti"); Shortcuts(other);
            Section("Scorciatoie con un'altra app in primo piano"); Background(other);
            Section("Chiusura, riapertura e sessione in ritardo"); Restart();
            Section("Uscita che sparisce durante l'uso"); Vanish();
            Section("Una sola uscita"); Single(other);
            Section("Solo tastiera"); KeyboardOnly();
            Section("Lingua"); Language();
            Section("Uscita dal menu, persistenza, avvio nell'area di notifica"); Persistence(other);
            Section("Avvia con Windows"); StartWithWindows();
        }
        finally
        {
            Endpoint.SetVisible(_two.Id, true);
            foreach (var t in _tones.Values) { t.Forget(router); t.Dispose(); }
            if (_app is { HasExited: false }) _app.Kill();
            Registry.CurrentUser.DeleteSubKeyTree(Reg, false);
        }
        check("Uscite predefinite di Windows mai cambiate", _defaults.SequenceEqual(Defaults()));
    }

    /// <summary>
    /// Un'installazione di JSound Manager 1.1.0 con preferenze, scorciatoie, un'app su un'altra uscita e la voce di avvio,
    /// poi Streamturn al suo posto. La cartella dei dati e la chiave del registro sono di prova, ma i percorsi sono quelli veri.
    /// </summary>
    public void Upgrade(string old)
    {
        _one = audio.Outputs().First(d => d.IsDefault);
        _two = audio.Outputs().First(d => d.State == OutputState.Active && d.Kind == OutputKind.Display && !d.IsDefault);
        _defaults = Defaults();
        Console.WriteLine($"\nAggiornamento da {Path.GetFileName(old)} {FileVersionInfo.GetVersionInfo(old).ProductVersion}. 1 = {_one.Name}, 2 = {_two.Name}");
        var root = Path.Combine(Path.GetTempPath(), "Streamturn.Prova", "upgrade");
        var legacy = Path.Combine(root, "JSoundManager");
        var config = Path.Combine(legacy, "config.json");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        Directory.CreateDirectory(legacy);
        Registry.CurrentUser.DeleteSubKeyTree(Reg, false);
        Environment.SetEnvironmentVariable("STREAMTURN_TEST_ROOT", root);
        Environment.SetEnvironmentVariable("STREAMTURN_TEST_REGISTRY", Reg);
        _tones["A"] = new(tone, "A", 18500);
        _tones["B"] = new(tone, "B", 19500);
        _tones["C"] = new(tone, "C", 17500);
        Thread.Sleep(1200);
        audio.Apply(audio.Sessions().Where(s => _tones.Values.Any(t => t.Pid == s.Pid)).Select(s => s.InstanceId).ToHashSet(), 1, false);
        JsonObject App(string n, int? mute, int? output) => new()
        {
            ["Key"] = Streamturn.Core.AppIdentity.KeyOf(_tones[n].Path), ["Path"] = _tones[n].Path, ["Name"] = "Prova " + n,
            ["MuteKey"] = mute is { } m ? new JsonObject { ["Modifiers"] = "Alt, Ctrl", ["Key"] = m } : null,
            ["OutputKey"] = output is { } o ? new JsonObject { ["Modifiers"] = "Alt, Ctrl", ["Key"] = o } : null,
        };
        var devices = new JsonArray([.. audio.Outputs().Where(d => d.State == OutputState.Active)
            .Select(d => (JsonNode)new JsonObject { ["Id"] = d.Id, ["Name"] = d.Name, ["Kind"] = d.Kind.ToString(), ["Enabled"] = d.Id == _one.Id || d.Id == _two.Id })]);
        File.WriteAllText(config, new JsonObject { ["Apps"] = new JsonArray(App("A", F8, F9), App("B", null, F10)), ["Devices"] = devices, ["TrayExplained"] = true, ["Language"] = "it" }.ToJsonString());
        using var other = new OtherWindow();
        string[] Values(string key) { using var k = Registry.CurrentUser.OpenSubKey(Reg + key); return k?.GetValueNames().Order().ToArray() ?? []; }
        object? RegValue(string key, string name) { using var k = Registry.CurrentUser.OpenSubKey(Reg + key); return k?.GetValue(name); }
        byte[] disabled = [3, 0, 0, 0, 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x01];
        Process Start(string file, string args = "") => Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false })!;
        try
        {
            Section("JSound Manager 1.1.0 con dati di prova");
            (_title, _trayTitle) = ("JSound Manager", "JSoundManager.Tray");
            _app = Start(old, $"--data \"{legacy}\"");
            check("La 1.1.0 apre le sue preferenze", Wait(() => Main(), 15000) is not null && Wait(() => Find("Volume di Prova B")) is not null);
            Thread.Sleep(900);
            Heard("Partenza", "ABC", "");
            Press(Out("A", _two));
            Until(() => Status(Out("A", _two)) == "in uso");
            Heard("1.1.0: A su 2", "BC", "A");
            Volume("B", 40);
            Thread.Sleep(600);
            check($"1.1.0: B al 40% ({Level("B", _one):0.00000})", Near(Level("B", _one), 0.4));
            Quit();
            check("1.1.0 chiusa con «Esci»", _app.HasExited);
            using (var run = Registry.CurrentUser.CreateSubKey(Reg + @"\Run")) run.SetValue("JSoundManager", $"\"{old}\" --tray");
            using (var ap = Registry.CurrentUser.CreateSubKey(Reg + @"\Explorer\StartupApproved\Run")) ap.SetValue("JSoundManager", disabled, RegistryValueKind.Binary);
            var before = File.ReadAllText(config);

            Section("Streamturn al posto di JSound Manager");
            (_title, _trayTitle) = ("Streamturn", "Streamturn.Tray");
            _app = Start(exe);
            check("Streamturn si apre", Wait(() => Main(), 15000) is not null);
            Thread.Sleep(1200);
            check("Stessa cartella dei dati, nessuna copia", Directory.GetDirectories(root).Select(Path.GetFileName).SequenceEqual(["JSoundManager"]));
            check("App e nomi conservati", Find("Volume di Prova A") is not null && Find("Volume di Prova B") is not null);
            Open("Scorciatoie");
            var fields = new[] { Field("A", "Attiva o disattiva mute"), Field("A", "Cambia uscita audio"), Field("B", "Cambia uscita audio") };
            check("Scorciatoie conservate: " + string.Join(" | ", fields), fields[0].Contains("F8") && fields[1].Contains("F9") && fields[2].Contains("F10"));
            Back();
            check("Uscite abilitate conservate", All(ControlType.Button).Count(e => Name(e).StartsWith("Prova A su ")) == 2);
            check($"Volume di B conservato ({Value("B"):0})", Math.Abs(Value("B") - 40) < 1.5);
            check("A risulta su 2", Status(Out("A", _two)) == "in uso");
            Heard("Routing conservato", "BC", "A");
            check($"B ancora al 40% ({Level("B", _one):0.00000})", Near(Level("B", _one), 0.4));
            check("Avvio con Windows: una sola voce, Streamturn: " + string.Join(", ", Values(@"\Run")), Values(@"\Run").SequenceEqual(["Streamturn"]) && (string?)RegValue(@"\Run", "Streamturn") == $"\"{exe}\" --tray");
            check("Avvio con Windows: resta disattivato come in Gestione attività", Values(@"\Explorer\StartupApproved\Run").SequenceEqual(["Streamturn"]) && ((byte[])RegValue(@"\Explorer\StartupApproved\Run", "Streamturn")!).SequenceEqual(disabled));
            Open("Impostazioni");
            check("L'interruttore lo mostra disattivato da Windows", Find("Avvia con Windows") is { } sw && State(sw) == ToggleState.Off && Text("Gestione attività") != "");
            Back();

            Section("Scorciatoie per singola app, muto e volume dopo l'aggiornamento");
            other.Activate();
            Keys.Chord(F8, Ctrl, Alt);
            Thread.Sleep(700);
            check($"Ctrl+Alt+F8 muta A ({Level("A", _two):0.00000})", Level("A", _two) < ToneApp.Amp * 0.02);
            Keys.Chord(F8, Ctrl, Alt);
            Thread.Sleep(700);
            check($"Ctrl+Alt+F8 riattiva A ({Level("A", _two):0.00000})", Near(Level("A", _two), 1));
            Keys.Chord(F9, Ctrl, Alt);
            Heard("Ctrl+Alt+F9: A torna su 1", "ABC", "");
            Keys.Chord(F10, Ctrl, Alt);
            Heard("Ctrl+Alt+F10: B su 2, A non si muove", "AC", "B");
            Keys.Chord(F9, Ctrl, Alt);
            Heard("Ctrl+Alt+F9: A su 2", "C", "AB");
            Activate();
            Volume("A", 50);
            Press(Find("Disattiva l'audio di Prova B")!);
            Thread.Sleep(600);
            check($"Dalla finestra: A al 50% ({Level("A", _two):0.00000}) e B muta ({Level("B", _two):0.00000})", Near(Level("A", _two), 0.5) && Level("B", _two) < ToneApp.Amp * 0.02);
            Press(Find("Riattiva l'audio di Prova B")!);
            Volume("A", 100);
            Thread.Sleep(500);

            Section("Una sola istanza fra vecchia e nuova versione");
            var again = Start(exe);
            check("Un secondo Streamturn si chiude", again.WaitForExit(8000) && !_app.HasExited);
            var older = Start(old, $"--data \"{legacy}\"");
            check("JSound Manager 1.1.0 non parte accanto a Streamturn", older.WaitForExit(8000) && !_app.HasExited);
            var windows = AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, _app.Id)).Cast<AutomationElement>().Count(e => Name(e) == "Streamturn");
            check("Resta una sola finestra", windows == 1);
            Thread.Sleep(600);
            Quit();
            check("Streamturn chiuso con «Esci»", _app.HasExited);
            check("Preferenze salvate nello stesso file", File.ReadAllText(config).Contains("\"Prova A\"") && File.Exists(config + ".bak"));

            Section("Migrazione ripetuta e avvio con Windows");
            var reg = (Values(@"\Run"), RegValue(@"\Run", "Streamturn"));
            _app = Start(exe, "--tray");
            Thread.Sleep(3000);
            check("Secondo avvio: voce di avvio invariata", Values(@"\Run").SequenceEqual(reg.Item1) && Equals(RegValue(@"\Run", "Streamturn"), reg.Item2) && Values(@"\Explorer\StartupApproved\Run").SequenceEqual(["Streamturn"]));
            other.Activate();
            Keys.Chord(F10, Ctrl, Alt);
            Heard("--tray: le scorciatoie funzionano subito", "BC", "A");
            var older2 = Start(old, $"--data \"{legacy}\"");
            check("La 1.1.0 lanciata dopo apre la finestra di Streamturn", older2.WaitForExit(8000) && Wait(() => Main(), 5000) is not null);
            Quit();
            _app = Start(old, $"--data \"{legacy}\"");
            (_title, _trayTitle) = ("JSound Manager", "JSoundManager.Tray");
            Wait(() => Main(), 15000);
            var newer = Start(exe);
            check("Streamturn non parte accanto alla 1.1.0", newer.WaitForExit(8000) && !_app.HasExited);
            Quit();
        }
        finally
        {
            foreach (var t in _tones.Values) { t.Forget(router); t.Dispose(); }
            if (_app is { HasExited: false }) _app.Kill();
            Registry.CurrentUser.DeleteSubKeyTree(Reg, false);
        }
        check("Uscite predefinite di Windows mai cambiate", _defaults.SequenceEqual(Defaults()));
    }

    // ---- Prove ------------------------------------------------------------------------

    private void AddApps()
    {
        Launch();
        foreach (var name in new[] { "A", "B", "C" })
        {
            if (name != "A") Press(Find("Aggiungi un'app"));
            var path = _tones[name].Path;
            var item = Wait(() => All(ControlType.Button).FirstOrDefault(e => Help(e).Equals(path, StringComparison.OrdinalIgnoreCase)));
            check($"{name} compare fra le app con audio aperto", item is not null);
            Press(item!);
            Thread.Sleep(700);
        }
        // Tutte si chiamano «Tone»: le prove successive usano nomi distinti, come se fossero app diverse.
        Quit();
        var file = Path.Combine(_data, "config.json");
        var json = JsonNode.Parse(File.ReadAllText(file))!;
        check("Tre app salvate, distinte per percorso", json["Apps"]!.AsArray().Count == 3);
        foreach (var a in json["Apps"]!.AsArray()) a!["Name"] = "Prova " + Path.GetFileName(Path.GetDirectoryName((string)a["Path"]!));
        File.WriteAllText(file, json.ToJsonString());
        Launch();
        check("Le tre righe tornano dopo il riavvio", "ABC".All(n => Find($"Volume di Prova {n}") is not null));
    }

    private void ChooseOutputs()
    {
        Open("Impostazioni");
        foreach (var d in audio.Outputs().Where(d => d.State == OutputState.Active))
        {
            var t = Find("Mostra " + d.Name);
            if (t is null) { check("Interruttore per " + d.Name, false); continue; }
            if (d.Id != _one.Id && d.Id != _two.Id) Toggle(t);
        }
        Thread.Sleep(600);
        Back();
        Thread.Sleep(300);
        check("Nelle righe restano solo le due uscite abilitate", All(ControlType.Button).Count(e => Name(e).StartsWith("Prova A su ")) == 2);
        check("Le uscite escluse restano attive in Windows", audio.Outputs().Count(d => d.State == OutputState.Active) >= 2 && _defaults.SequenceEqual(Defaults()));
    }

    private void Direct()
    {
        Heard("Partenza", "ABC", "");
        Press(Out("A", _two));
        check("L'icona si accende solo a cambio avvenuto", Until(() => Status(Out("A", _two)) == "in uso"));
        Heard("Clic: A su 2", "BC", "A");
        Volume("B", 30);
        Press(Find("Disattiva l'audio di Prova A")!);
        Thread.Sleep(500);
        var (a, b) = (Level("A", _two), Level("B", _one));
        check($"A muta ({a:0.00000}) e B al 30% ({b:0.00000}) insieme", a < ToneApp.Amp * 0.02 && Near(b, 0.3));
        Volume("A", 60);
        Press(Find("Riattiva l'audio di Prova A")!);
        Thread.Sleep(500);
        check($"A riattivata al 60% ({Level("A", _two):0.00000})", Near(Level("A", _two), 0.6));
        Press(Out("A", _one));
        Until(() => Status(Out("A", _one)) == "in uso");
        Thread.Sleep(400);
        check($"Tornando su 1 il volume resta al 60% ({Level("A", _one):0.00000})", Near(Level("A", _one), 0.6));
        Volume("A", 100); Volume("B", 100);
        Thread.Sleep(400);
        Heard("Entrambe di nuovo su 1", "ABC", "");
    }

    private void Sticky()
    {
        Press(Out("C", _two));
        Thread.Sleep(3200);
        check($"C resta segnata su 1 («{Status(Out("C", _one))}»), 2 è «{Status(Out("C", _two))}»", Status(Out("C", _one)) == "in uso" && Status(Out("C", _two)) == "assegnata, in attesa");
        Heard("L'audio di C è davvero rimasto su 1", "ABC", "");
        Volume("C", 50);
        Thread.Sleep(400);
        var levels = audio.Sessions().Where(s => s.Pid == _tones["C"].Pid && s.Playing).Select(s => s.Volume).ToList();
        check($"Il cursore agisce su entrambe le sessioni ({string.Join(" e ", levels)})", levels.Count == 2 && levels.All(v => Math.Abs(v - 0.5) < 0.01));
        Reopen("C", "--mode wasapi --sessions 2");
        check("Riaperto l'audio, C è su 2", Until(() => Status(Out("C", _two)) == "in uso", 5000));
        Heard("C su 2 dopo la riapertura", "AB", "C");
    }

    private void Shortcuts(OtherWindow other)
    {
        Open("Scorciatoie di Prova B");
        check("La tastiera nella riga porta al campo: " + Focused(), Focused().StartsWith("Attiva o disattiva mute, Prova B:"));
        Back();
        Open("Scorciatoie");
        Assign("A", "Attiva o disattiva mute", F9);
        check("Assegnata " + Field("A", "Attiva o disattiva mute"), Field("A", "Attiva o disattiva mute").EndsWith("Ctrl + Alt + F9"));
        Assign("A", "Cambia uscita audio", F10);
        check("Assegnata " + Field("A", "Cambia uscita audio"), Field("A", "Cambia uscita audio").EndsWith("Ctrl + Alt + F10"));
        Assign("B", "Attiva o disattiva mute", F9);
        check("Conflitto interno segnalato: " + Text("Già usata"), Text("Già usata").Contains("Prova A") && Field("B", "Attiva o disattiva mute").EndsWith("nessuna scorciatoia"));
        check("Un altro programma occupa Ctrl+Alt+F11", other.Take(F11));
        Assign("B", "Cambia uscita audio", F11);
        check("Rifiuto di Windows segnalato: " + Text("è già usata da Windows"), Text("è già usata da Windows").Length > 0 && other.Hits == 0);
        Assign("B", "Cambia uscita audio", F8);
        check("Modificabile: " + Field("B", "Cambia uscita audio"), Field("B", "Cambia uscita audio").EndsWith("F8"));
        Press(Find("Rimuovi la scorciatoia «Cambia uscita audio» di Prova B")!);
        Thread.Sleep(300);
        check("Rimossa", Field("B", "Cambia uscita audio").EndsWith("nessuna scorciatoia"));
        Back();
        Open("Scorciatoie e opzioni di Prova B");
        Press(Out("B", _two));
        Until(() => Status(Out("B", _two)) == "in uso");
        Press(Find("Prova B: segui l'uscita predefinita"));
        check("«Segui l'uscita predefinita» riporta solo B", Until(() => Status(Out("B", _one)) == "in uso") && router.Assigned(_tones["B"].Pid) is null && router.Assigned(_tones["C"].Pid) == _two.Id);
        Back();
    }

    private void Background(OtherWindow other)
    {
        Tell("A", "play");
        other.Activate();
        check("Un'altra finestra è in primo piano", other.IsForeground);
        Keys.Chord(F10, Ctrl, Alt);
        var box = Overlay();
        check("Riquadro: " + box, box.Contains(_two.Name));
        Heard("Ctrl+Alt+F10: A passa a 2", "B", "AC");
        check("Il fuoco resta all'altra finestra", other.IsForeground);
        Close();
        check("Finestra chiusa, Streamturn ancora attivo", Until(() => Main() is null) && !_app.HasExited);
        other.Activate();
        Keys.Chord(F10, Ctrl, Alt);
        Heard("Dall'area di notifica: A torna a 1", "AB", "C");
        Keys.Hold(F10, 30, Ctrl, Alt);
        Heard("Tasto tenuto premuto (30 ripetizioni): un solo cambio", "B", "AC");
        Keys.Hold(F9, 30, Ctrl, Alt);
        Heard("Mute tenuto premuto: un solo cambio", "B", "C");
        Keys.Chord(F9, Ctrl, Alt);
        Heard("Mute di nuovo: A torna", "B", "AC");
        Launch(second: true);
        check("Aprire di nuovo l'EXE mostra la finestra esistente", Main() is not null && Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Count(p => p.Id == _app.Id) == 1);
    }

    private void Restart()
    {
        Volume("A", 40);
        Thread.Sleep(600);
        _tones["A"].Dispose();
        check("Riga «Chiusa»", Until(() => Text("Chiusa") == "Chiusa", 5000));
        check("Comandi disattivati", !Find("Volume di Prova A")!.Current.IsEnabled && !Out("A", _one)!.Current.IsEnabled);
        Keys.Chord(F9, Ctrl, Alt);
        check("La scorciatoia dice perché: " + Overlay(), Overlay().Contains("È chiusa"));
        _tones["A"] = new(tone, "A", 18500, "--delay 5000", copy: false);
        check("Aperta senza audio: riconosciuta", Until(() => Text("Aperta, non ha").Length > 0, 4500));
        check("Sessione in ritardo: la riga si aggiorna da sola", Until(() => Status(Out("A", _two)) == "in uso", 9000));
        Thread.Sleep(600);
        check($"Uscita e volume (40%) ripresi ({Level("A", _two):0.00000})", Near(Level("A", _two), 0.4));
        Volume("A", 100);
        Thread.Sleep(600);
    }

    private void Vanish()
    {
        Endpoint.SetVisible(_two.Id, false);
        check("L'icona dell'uscita sparisce", Until(() => Out("A", _two) is null, 5000));
        check("A segnata dove si sente davvero", Until(() => Status(Out("A", _one)) == "in uso", 5000));
        check("Nota: " + Text("non è disponibile"), Text("non è disponibile").Contains(_two.Name));
        Thread.Sleep(500);
        var on1 = Level("A", _one);
        check($"A si sente su 1 ({on1:0.00000})", on1 > ToneApp.Amp * 0.5);
        Open("Impostazioni");
        check("Nelle Impostazioni: " + Text("Disattivata in Windows"), Text("Disattivata in Windows").Length > 0);
        Back();
        Endpoint.SetVisible(_two.Id, true);
        check("Uscita tornata, A di nuovo su 2", Until(() => Status(Out("A", _two)) == "in uso", 8000));
        Thread.Sleep(800);
        check("A si sente su 2", Level("A", _two) > ToneApp.Amp * 0.5);
        Reopen("C", "--mode wasapi --sessions 2"); // teneva aperta l'uscita sparita: il suo flusso è morto
        Thread.Sleep(1500);
    }

    private void Single(OtherWindow other)
    {
        Press(Out("A", _one));
        Until(() => Status(Out("A", _one)) == "in uso");
        Open("Impostazioni");
        Toggle(Find("Mostra " + _two.Name)!);
        Thread.Sleep(500);
        Back();
        other.Activate();
        Keys.Chord(F10, Ctrl, Alt);
        Thread.Sleep(400);
        check("Riquadro: " + Overlay(), Overlay().Contains("Nessun'altra uscita disponibile"));
        check("A resta su 1", Level("A", _one) > ToneApp.Amp * 0.5);
        Open("Impostazioni");
        Toggle(Find("Mostra " + _two.Name)!);
        Back();
        Thread.Sleep(500);
    }

    private void KeyboardOnly()
    {
        Activate();
        Find("Aggiungi un'app")!.SetFocus();
        var path = new List<string>();
        for (int i = 0; i < 9; i++) { Keys.Chord(Tab); Thread.Sleep(80); path.Add(Focused()); }
        check("Ordine di Tab: " + string.Join(" → ", path), path is ["Scorciatoie", "Impostazioni", "Scorciatoie e opzioni di Prova A", "Scorciatoie di Prova A", "Disattiva l'audio di Prova A", "Volume di Prova A", var one, var two, "Scorciatoie e opzioni di Prova B"] && one.StartsWith("Prova A su") && two.StartsWith("Prova A su"));
        Open("Impostazioni");
        path.Clear();
        for (int i = 0; i < 12; i++) { Keys.Chord(Tab); Thread.Sleep(80); path.Add(Focused()); }
        check("Con il foglio aperto Tab resta nel foglio", path.Contains("Avvia con Windows") && path.Contains("Torna alle app") && !path.Any(p => p.Contains("Prova")));
        Keys.Chord(0x1B);
        Thread.Sleep(300);
        check("Esc chiude il foglio e il fuoco torna su: " + Focused(), Focused() == "Impostazioni" && Find("Torna alle app") is null);
        Out("A", _two)!.SetFocus();
        Keys.Chord(Space);
        check("Spazio sull'icona cambia uscita", Until(() => Status(Out("A", _two)) == "in uso"));
        Volume("A", 50);
        Find("Volume di Prova A")!.SetFocus();
        Keys.Chord(Right); Keys.Chord(Right);
        Thread.Sleep(900);
        check("Frecce sul volume: 50 → " + Value("A"), Value("A") == 52);
        Volume("A", 100);
    }

    private void Language()
    {
        Activate();
        Open("Impostazioni");
        Press(Find("English"));
        var back = Wait(() => Find("Back to apps"), 6000);
        int windows() => AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, _app.Id)).Cast<AutomationElement>().Count(e => Name(e) == "Streamturn");
        check("English: la finestra si ricrea con le Impostazioni aperte", back is not null && Find("Settings") is not null && Find("Add an app") is not null && Find("Impostazioni") is null && windows() == 1);
        check("English: righe e comandi tradotti", Find("Volume of Prova A") is not null && Find("Shortcuts for Prova A") is not null && Find("Start with Windows") is not null);
        Thread.Sleep(600);
        check("La scelta è salvata", File.ReadAllText(Path.Combine(_data, "config.json")).Contains("\"Language\": \"en\""));
        Press(Find("Italiano"));
        check("Di nuovo in italiano", Wait(() => Find("Torna alle app"), 6000) is not null && Find("Volume di Prova A") is not null && windows() == 1);
        Back();
    }

    private void Persistence(OtherWindow other)
    {
        var before = File.ReadAllText(Path.Combine(_data, "config.json"));
        Quit();
        check("«Esci» chiude davvero il processo", _app.HasExited);
        Launch(tray: true);
        check("--tray: nessuna finestra", Main() is null);
        other.Activate();
        Heard("Prima della scorciatoia", "B", "AC");
        Keys.Chord(F10, Ctrl, Alt);
        Heard("Dopo il riavvio la scorciatoia funziona", "AB", "C");
        Launch(second: true);
        check("Scorciatoie, uscite escluse e app conservate", "ABC".All(n => Find($"Volume di Prova {n}") is not null)
            && All(ControlType.Button).Count(e => Name(e).StartsWith("Prova B su ")) == 2 && before.Contains("\"MuteKey\""));
    }

    private void StartWithWindows()
    {
        string? Entry() { using var k = Registry.CurrentUser.OpenSubKey(Reg + @"\Run"); return k?.GetValue("Streamturn") as string; }
        Open("Impostazioni");
        var t = Find("Avvia con Windows");
        if (t is null) { check("Interruttore assente. Comandi visibili: " + string.Join(", ", All(ControlType.Button).Select(Name)), false); return; }
        check("Disattivato al primo avvio", State(t) == ToggleState.Off);
        try
        {
            Toggle(t); Thread.Sleep(300);
            check("Voce creata: " + Entry(), Entry() == $"\"{exe}\" --tray");
        }
        finally
        {
            if (Entry() is not null) Toggle(Find("Avvia con Windows")!);
            Thread.Sleep(300);
        }
        check("Voce tolta", Entry() is null);
        Back();
    }

    // ---- Interfaccia ------------------------------------------------------------------

    private void Launch(bool tray = false, bool second = false)
    {
        var p = Process.Start(exe, $"--data \"{_data}\"" + (tray ? " --tray" : ""));
        if (second) p.WaitForExit(8000); else _app = p;
        if (tray) Thread.Sleep(2500); else if (Wait(() => Main(), 15000) is null) throw new InvalidOperationException("La finestra non si è aperta");
        Thread.Sleep(900);
    }

    private AutomationElement? Window(string title) => AutomationElement.RootElement.FindFirst(TreeScope.Children,
        new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, _app.Id), new PropertyCondition(AutomationElement.NameProperty, title)));
    private AutomationElement? Main() => Window(_title);
    private IEnumerable<AutomationElement> All(ControlType type) => Main()?.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, type)).Cast<AutomationElement>() ?? [];
    private AutomationElement? Find(string name) => Main()?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name));
    private AutomationElement? Out(string app, OutputDevice d) => Find($"Prova {app} su {d.Name}");
    private static string Name(AutomationElement e) => e.Current.Name;
    private static string Help(AutomationElement e) => e.Current.HelpText;
    private static string Status(AutomationElement? e) { try { return e?.Current.ItemStatus ?? ""; } catch (ElementNotAvailableException) { return ""; } }
    private static string Focused() => AutomationElement.FocusedElement.Current.Name;
    private string Text(string part) => All(ControlType.Text).Select(Name).FirstOrDefault(n => n.Contains(part)) ?? "";
    private string Overlay() => Wait(() => Window("Esito della scorciatoia"), 1500)?.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>().Aggregate("", (s, e) => s + (s.Length > 0 ? ": " : "") + Name(e)) ?? "";
    private static void Press(AutomationElement? e) => ((InvokePattern)(e ?? throw new InvalidOperationException("Comando non trovato")).GetCurrentPattern(InvokePattern.Pattern)).Invoke();
    private static void Toggle(AutomationElement e) => ((TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
    private static ToggleState State(AutomationElement e) => ((TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState;
    private void Open(string sheet) { Press(All(ControlType.Button).First(e => Name(e) == sheet)); Thread.Sleep(450); }
    private void Back() => Open("Torna alle app");
    private void Volume(string app, double v) => ((RangeValuePattern)Find("Volume di Prova " + app)!.GetCurrentPattern(RangeValuePattern.Pattern)).SetValue(v);
    private double Value(string app) => ((RangeValuePattern)Find("Volume di Prova " + app)!.GetCurrentPattern(RangeValuePattern.Pattern)).Current.Value;
    private string Field(string app, string label) => All(ControlType.Button).Select(Name).FirstOrDefault(n => n.StartsWith($"{label}, Prova {app}:")) ?? "";

    private void Assign(string app, string label, int key)
    {
        Activate();
        var field = All(ControlType.Button).First(e => Name(e).StartsWith($"{label}, Prova {app}:"));
        field.SetFocus();
        Press(field);
        Thread.Sleep(250);
        Keys.Chord(key, Ctrl, Alt);
        Thread.Sleep(450);
    }

    private void Activate() { Foreground.Set(new(Main()!.Current.NativeWindowHandle)); Thread.Sleep(250); }
    private void Close() => ((WindowPattern)Main()!.GetCurrentPattern(WindowPattern.Pattern)).Close();

    /// <summary>Apre il menu dell'icona nell'area di notifica, con lo stesso messaggio che manda Explorer, e sceglie «Esci».</summary>
    private void Quit()
    {
        nint tray = 0;
        EnumWindows((h, _) => { GetWindowThreadProcessId(h, out int pid); var t = new System.Text.StringBuilder(60); GetWindowText(h, t, 60); if (pid == _app.Id && t.ToString() == _trayTitle) tray = h; return true; }, 0);
        PostMessage(tray, 0x8001, 0, 0x7B);
        var exit = Wait(() => AutomationElement.RootElement.FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, _app.Id),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem), new PropertyCondition(AutomationElement.NameProperty, "Esci"))), 5000);
        Press(exit);
        _app.WaitForExit(6000);
    }

    // ---- Ascolto ----------------------------------------------------------------------

    private double Level(string app, OutputDevice d) => Loopback.Measure(d.Id, [_tones[app].Freq])[0];
    private static bool Near(double level, double part) => Math.Abs(level / ToneApp.Amp - part) < 0.06;
    private string[] Defaults() => [audio.DefaultOutput(0)!, audio.DefaultOutput(1)!, audio.DefaultOutput(2)!];

    private void Heard(string what, string on1, string on2)
    {
        Thread.Sleep(1200);
        string On(OutputDevice d) { var v = Loopback.Measure(d.Id, [.. "ABC".Select(n => _tones[n.ToString()].Freq)]); return string.Concat("ABC".Where((_, i) => v[i] > ToneApp.Amp * 0.05)); }
        var (a, b) = (On(_one), On(_two));
        check($"{what}: su 1 si sente [{a}], su 2 [{b}]", a == on1 && b == on2 && _defaults.SequenceEqual(Defaults()));
    }

    private void Tell(string app, string command) => _tones[app].Send(command);
    private void Reopen(string app, string extra) { var f = _tones[app].Freq; _tones[app].Dispose(); Thread.Sleep(500); _tones[app] = new(tone, app, f, extra, copy: false); }
    private static void Section(string title) => Console.WriteLine($"\n  {title}");
    private static bool Until(Func<bool> f, int ms = 4000) { for (var w = Stopwatch.StartNew(); w.ElapsedMilliseconds < ms; Thread.Sleep(60)) if (f()) return true; return f(); }
    private static T? Wait<T>(Func<T?> f, int ms = 4000) where T : class { T? r = null; Until(() => (r = f()) is not null, ms); return r; }

    private delegate bool EnumProc(nint h, nint l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc p, nint l);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint h, int m, nint w, nint l);
}

/// <summary>Tasti veri, come da tastiera.</summary>
internal static class Keys
{
    public static void Chord(int key, params int[] mods) => Hold(key, 1, mods);
    public static void Hold(int key, int repeats, params int[] mods)
    {
        foreach (int m in mods) Send(m, false);
        for (int i = 0; i < repeats; i++) { Send(key, false); Thread.Sleep(30); }
        Send(key, true);
        foreach (int m in mods) Send(m, true);
    }
    private static void Send(int key, bool up)
    {
        var i = new Input { Type = 1, Key = (ushort)key, Flags = (up ? 2u : 0) | (key is >= 0x21 and <= 0x2E ? 1u : 0) };
        SendInput(1, ref i, Marshal.SizeOf<Input>());
        Thread.Sleep(15);
    }
    [StructLayout(LayoutKind.Explicit, Size = 40)] private struct Input { [FieldOffset(0)] public int Type; [FieldOffset(8)] public ushort Key; [FieldOffset(10)] public ushort Scan; [FieldOffset(12)] public uint Flags; }
    [DllImport("user32.dll")] private static extern uint SendInput(int n, ref Input i, int size);
}

internal static class Foreground
{
    public static void Set(nint h)
    {
        // Windows concede il primo piano solo a chi ha appena ricevuto input: ci si aggancia al thread che ce l'ha.
        int mine = GetCurrentThreadId(), theirs = GetWindowThreadProcessId(GetForegroundWindow(), 0);
        AttachThreadInput(mine, theirs, true);
        SetForegroundWindow(h);
        AttachThreadInput(mine, theirs, false);
    }
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint h, nint pid);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(int a, int b, bool on);
    [DllImport("kernel32.dll")] private static extern int GetCurrentThreadId();
}

/// <summary>Un'altra applicazione: tiene il primo piano e può occupare una scorciatoia.</summary>
internal sealed class OtherWindow : IDisposable
{
    private readonly System.Windows.Threading.Dispatcher _ui;
    private nint _handle;
    public int Hits;

    public OtherWindow()
    {
        var ready = new TaskCompletionSource<System.Windows.Threading.Dispatcher>();
        var t = new Thread(() =>
        {
            var w = new System.Windows.Window { Title = "Altra applicazione di prova", Width = 420, Height = 160, WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen, ShowActivated = false };
            w.Show();
            _handle = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            System.Windows.Interop.HwndSource.FromHwnd(_handle).AddHook((nint _, int m, nint _, nint _, ref bool _) => { if (m == 0x312) Hits++; return 0; });
            ready.SetResult(w.Dispatcher);
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        _ui = ready.Task.Result;
    }

    public void Activate() { Foreground.Set(_handle); Thread.Sleep(300); }
    public bool IsForeground => Foreground.GetForegroundWindow() == _handle;
    public bool Take(int key) => _ui.Invoke(() => RegisterHotKey(_handle, 1, 3, key));
    public void Dispose() => _ui.InvokeShutdown();
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint h, int id, int mods, int key);
}

/// <summary>Disattiva e riattiva un'uscita come il pannello Audio di Windows. Interfaccia non documentata, usata solo da questa prova.</summary>
internal static class Endpoint
{
    public static void SetVisible(string id, bool visible)
    {
        var o = Activator.CreateInstance(Type.GetTypeFromCLSID(new("870af99c-171d-4f9e-af0d-e63df40c2bc9"))!)!;
        try { Marshal.ThrowExceptionForHR(((IPolicyConfig)o).SetEndpointVisibility(id, visible ? 1 : 0)); } finally { Marshal.ReleaseComObject(o); }
    }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void Slot0(); void Slot1(); void Slot2(); void Slot3(); void Slot4(); void Slot5(); void Slot6(); void Slot7(); void Slot8(); void Slot9(); void Slot10();
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
    }
}
