using System.IO;
using JSoundManager.Core;

namespace JSoundManager.Tests;

public class SettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "JSoundManager.Tests", Guid.NewGuid().ToString("N"));
    private readonly FakeHotkeys _windows = new();
    private static readonly Hotkey M = new(Mod.Ctrl | Mod.Alt, 0x4D), O = new(Mod.Ctrl | Mod.Alt, 0x4F);

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private (SettingsStore, Hotkeys, AppEntry, AppEntry) Two()
    {
        var store = new SettingsStore(_folder);
        var (a, b) = (AppEntry.From(@"C:\a\a.exe"), AppEntry.From(@"C:\b\b.exe"));
        store.Update(s => s with { Apps = [a, b] });
        return (store, new(store, _windows), a, b);
    }

    [Fact]
    public void Le_preferenze_tornano_uguali()
    {
        var (store, keys, a, _) = Two();
        keys.Assign(a.Id, HotkeyAction.Mute, M);
        store.Update(s => s.With(a.Id, x => x with { Volume = 0.35f, Muted = true, Output = "{dev}" }) with { Devices = [new("{dev}", "Cuffie «blu»", Audio.OutputKind.Headset, false)], ShowFeedback = false });
        var before = store.Current;
        store.Dispose();
        using var again = new SettingsStore(_folder);
        Assert.Equal(before.Apps, again.Current.Apps);
        Assert.Equal(before.Devices, again.Current.Devices);
        Assert.False(again.Current.ShowFeedback);
    }

    [Theory]
    [InlineData("{ non è json")]
    [InlineData("""{ "Apps": null }""")]
    [InlineData("")]
    public void File_danneggiato_ripiega_sulla_copia(string broken)
    {
        var (store, _, a, _) = Two();
        store.Save();
        store.Update(s => s with { ShowFeedback = false });
        store.Dispose();
        File.WriteAllText(Path.Combine(_folder, "config.json"), broken);
        using var again = new SettingsStore(_folder);
        Assert.Contains(again.Current.Apps, x => x.Id == a.Id);
        Assert.NotNull(again.Problem);
        Assert.True(File.Exists(Path.Combine(_folder, "config.json.danneggiato")));
    }

    [Fact]
    public void Scorciatoia_gia_usata_in_JSound_viene_rifiutata()
    {
        var (store, keys, a, b) = Two();
        Assert.Null(keys.Assign(a.Id, HotkeyAction.Mute, M));
        Assert.Contains(a.Name, keys.Assign(b.Id, HotkeyAction.Output, M));
        Assert.NotNull(keys.Assign(a.Id, HotkeyAction.Output, M));
        Assert.Null(store.Current.App(b.Id)!.OutputKey);
        Assert.Single(_windows.Registered);
        store.Dispose();
    }

    [Fact]
    public void Scorciatoia_di_un_altro_programma_lascia_la_precedente()
    {
        var (store, keys, a, _) = Two();
        _windows.Taken.Add(O);
        Assert.Null(keys.Assign(a.Id, HotkeyAction.Mute, M));
        Assert.NotNull(keys.Assign(a.Id, HotkeyAction.Mute, O));
        Assert.Equal(M, store.Current.App(a.Id)!.MuteKey);
        Assert.Equal(M, Assert.Single(_windows.Registered).Value);
        store.Dispose();
    }

    [Fact]
    public void Scorciatoia_occupata_all_avvio_resta_salvata_e_segnalata()
    {
        var (store, keys, a, _) = Two();
        keys.Assign(a.Id, HotkeyAction.Mute, M);
        _windows.Registered.Clear();
        _windows.Taken.Add(M);
        var later = new Hotkeys(store, _windows);
        later.Resume();
        Assert.NotNull(later.Problem(a.Id, HotkeyAction.Mute));
        Assert.Equal(M, store.Current.App(a.Id)!.MuteKey);
        _windows.Taken.Clear();
        later.Resume();
        Assert.Null(later.Problem(a.Id, HotkeyAction.Mute));
        store.Dispose();
    }

    [Fact]
    public void Modifica_rimozione_ed_evento()
    {
        var (store, keys, a, b) = Two();
        keys.Assign(a.Id, HotkeyAction.Mute, M);
        keys.Assign(a.Id, HotkeyAction.Mute, O);
        keys.Assign(b.Id, HotkeyAction.Output, M);
        var pressed = new List<(Guid, HotkeyAction)>();
        keys.Pressed += (id, x) => pressed.Add((id, x));
        keys.OnPressed(_windows.Registered.Single(r => r.Value == M).Key);
        Assert.Equal([(b.Id, HotkeyAction.Output)], pressed);
        keys.Assign(a.Id, HotkeyAction.Mute, null);
        Assert.Equal(M, Assert.Single(_windows.Registered).Value);
        store.Dispose();
    }

    [Theory]
    [InlineData(Mod.None, 0x4D, false)]
    [InlineData(Mod.Shift, 0x4D, false)]
    [InlineData(Mod.Ctrl, 0x4D, true)]
    [InlineData(Mod.None, 0x77, true)]
    public void Un_tasto_di_scrittura_da_solo_non_vale(Mod mods, int key, bool ok) => Assert.Equal(ok, new Hotkey(mods, key).Invalid() is null);
}
