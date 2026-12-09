using System.IO;
using JSoundManager.Audio;
using JSoundManager.Core;

// La lingua è globale: un test in inglese non deve cambiare i testi di un altro che gira insieme.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace JSoundManager.Tests;

public class LangTests : IDisposable
{
    private const string Music = @"C:\Musica\musica.exe";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "JSoundManager.Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        L.En = false;
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public void Primo_avvio_senza_preferenze()
    {
        using var store = new SettingsStore(_folder);
        Assert.True(store.Fresh);
        Assert.Null(store.Current.Language);
    }

    [Fact]
    public void Le_preferenze_di_una_versione_precedente_non_sono_un_primo_avvio()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "config.json"), """{ "Apps": [], "Devices": [] }""");
        using var store = new SettingsStore(_folder);
        Assert.False(store.Fresh);
        Assert.Null(store.Current.Language); // all'avvio diventa italiano
    }

    [Fact]
    public void La_lingua_scelta_resta()
    {
        using (var store = new SettingsStore(_folder)) store.Update(s => s with { Language = L.English });
        using var again = new SettingsStore(_folder);
        Assert.Equal(L.English, again.Current.Language);
        Assert.False(again.Fresh);
    }

    [Fact]
    public void Messaggi_e_tasti_in_inglese()
    {
        L.En = true;
        using var w = new FakeWindows("A", "B");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1);
        w.View(a);
        w.SetState("B", OutputState.NotPresent);
        w.Mixer.Cycle(a.Id, true);
        Assert.Equal("No other output available", Assert.Single(w.Notices).Text);
        Assert.Equal("Ctrl + Shift + Page Up", new Hotkey(Mod.Ctrl | Mod.Shift, 0x21).ToString());
        Assert.Equal("Speakers and Monitor", L.Join(["Speakers", "Monitor"]));
        L.En = false;
        Assert.Equal("Ctrl + Maiusc + Pag su", new Hotkey(Mod.Ctrl | Mod.Shift, 0x21).ToString());
    }

    [Fact]
    public void Una_combinazione_gia_usata_lo_dice_nella_lingua_scelta()
    {
        L.En = true;
        using var store = new SettingsStore(_folder);
        var (x, y) = (AppEntry.From(@"C:\x\x.exe") with { Name = "Game" }, AppEntry.From(@"C:\y\y.exe"));
        store.Update(s => s with { Apps = [x, y] });
        var keys = new Hotkeys(store, new FakeHotkeys());
        var k = new Hotkey(Mod.Ctrl | Mod.Alt, 0x47);
        Assert.Null(keys.Assign(x.Id, HotkeyAction.Mute, k));
        Assert.Equal("Already used for “Mute or unmute” in Game", keys.Assign(y.Id, HotkeyAction.Output, k));
    }
}
