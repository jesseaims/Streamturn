using JSoundManager.Audio;
using JSoundManager.Core;

namespace JSoundManager.Tests;

public class MixerTests
{
    private const string Music = @"C:\Musica\music.exe", Game = @"C:\Giochi\game.exe";

    [Fact]
    public void Cambio_diretto_sposta_solo_l_app_scelta()
    {
        using var w = new FakeWindows("A", "B");
        var (music, game) = (w.Add(Music), w.Add(Game));
        w.Start(1, Music); w.Start(2, Game); w.Play(1); w.Play(2);
        w.View(music);
        w.Mixer.Route(music.Id, "B");
        Assert.Equal(["B"], w.View(music).On);
        Assert.Equal(["A"], w.View(game).On);
        Assert.Equal("A", w.Devices.Single(d => d.IsDefault).Id);
        Assert.Equal(NoticeKind.Done, Assert.Single(w.Notices).Kind);
    }

    [Fact]
    public void Se_l_audio_non_si_sposta_non_segna_la_nuova_uscita()
    {
        using var w = new FakeWindows("A", "B");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1); w.Stuck.Add(1);
        w.View(a);
        w.Mixer.Route(a.Id, "B");
        var v = w.View(a);
        Assert.Equal(["A"], v.On);
        Assert.Equal("B", v.Switching);
        Assert.Empty(w.Notices);
        v = w.After(a, Mixer.VerifyMs);
        Assert.Equal(["A"], v.On);
        Assert.Equal("B", v.Waiting);
        Assert.Null(v.Switching);
        Assert.Equal(NoticeKind.Waiting, Assert.Single(w.Notices).Kind);
        // Alla riapertura dell'audio il cambio ha effetto
        w.Live.Clear(); w.Play(1);
        v = w.View(a);
        Assert.Equal(["B"], v.On);
        Assert.Null(v.Waiting);
    }

    [Fact]
    public void App_in_silenzio_il_cambio_vale_dal_prossimo_suono()
    {
        using var w = new FakeWindows("A", "B");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1, playing: false);
        w.View(a);
        w.Mixer.Route(a.Id, "B");
        var v = w.After(a, Mixer.SettleMs);
        Assert.Empty(v.On);
        Assert.Equal("B", v.Next);
        Assert.Equal(NoticeKind.Waiting, Assert.Single(w.Notices).Kind);
    }

    [Fact]
    public void Se_Windows_accetta_ma_non_registra_e_un_errore()
    {
        using var w = new FakeWindows("A", "B") { Ignore = true };
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1);
        w.Mixer.Route(a.Id, "B");
        Assert.Equal(NoticeKind.Problem, Assert.Single(w.Notices).Kind);
        Assert.Null(w.View(a).Switching);
    }

    [Fact]
    public void Routing_non_supportato_lascia_funzionare_volume_e_muto()
    {
        using var w = new FakeWindows("A", "B") { Unavailable = "Non supportato" };
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1);
        w.Mixer.Route(a.Id, "B");
        Assert.Equal("Non supportato", Assert.Single(w.Notices).Text);
        w.Mixer.SetVolume(a.Id, 0.3f);
        w.Mixer.ToggleMute(a.Id);
        var v = w.View(a);
        Assert.Equal(0.3f, v.Volume);
        Assert.True(v.Muted);
    }

    [Fact]
    public void Giro_delle_uscite_salta_escluse_e_scollegate()
    {
        using var w = new FakeWindows("A", "B", "C", "D");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1);
        w.View(a);
        w.SetState("B", OutputState.Unplugged);
        w.Store.Update(s => s with { Devices = [.. s.Devices.Select(d => d.Id == "C" ? d with { Enabled = false } : d)] });
        w.Mixer.Cycle(a.Id, true);
        Assert.Equal(["D"], w.View(a).On);
        w.Mixer.Cycle(a.Id, true);
        Assert.Equal(["A"], w.View(a).On);
    }

    [Fact]
    public void Due_pressioni_rapide_fanno_due_passi()
    {
        using var w = new FakeWindows("A", "B", "C");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1); w.Stuck.Add(1);
        w.View(a);
        w.Mixer.Cycle(a.Id, true);
        w.Mixer.Cycle(a.Id, true);
        Assert.Equal("C", w.View(a).Switching);
    }

    [Fact]
    public void Una_sola_uscita_avvisa_e_non_cambia_nulla()
    {
        using var w = new FakeWindows("A", "B");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1);
        w.View(a);
        w.SetState("B", OutputState.NotPresent);
        w.Mixer.Cycle(a.Id, true);
        Assert.Equal("Nessun'altra uscita disponibile", Assert.Single(w.Notices).Text);
        Assert.True(w.Notices[0].FromHotkey);
        Assert.Empty(w.Policy);
    }

    [Fact]
    public void Uscita_che_sparisce_mostra_dove_si_sente_davvero()
    {
        using var w = new FakeWindows("A", "B");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1);
        w.Mixer.Route(a.Id, "B");
        w.View(a);
        w.SetState("B", OutputState.Unplugged);
        var v = w.View(a);
        Assert.Equal(["A"], v.On);
        Assert.Equal("B", v.Missing);
        w.SetState("B", OutputState.Active);
        w.View(a);
        v = w.View(a);
        Assert.Equal(["B"], v.On);
        Assert.Null(v.Missing);
    }

    [Theory]
    [InlineData(false)] // Windows accetta il cambio, ma l'audio non si sposta ancora
    [InlineData(true)] // Windows toglie l'assegnazione e rifiuta quella nuova
    public void Uscita_appena_tornata_e_non_ancora_pronta_si_riprova(bool refuses)
    {
        using var w = new FakeWindows("A", "B");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1);
        w.Mixer.Route(a.Id, "B"); w.View(a);
        w.SetState("B", OutputState.Unplugged); w.View(a);
        w.SetState("B", OutputState.Active);
        if (refuses) w.Refuse = "B"; else w.Stuck.Add(1);
        w.View(a);
        Assert.Equal(["A"], w.After(a, 500).On);
        w.Refuse = null; w.Stuck.Clear();
        w.After(a, 1000);
        Assert.Equal(["B"], w.View(a).On);
    }

    [Fact]
    public void Uscita_tolta_mentre_era_assente_non_viene_rimessa()
    {
        using var w = new FakeWindows("A", "B");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1);
        w.Mixer.Route(a.Id, "B"); w.View(a);
        w.SetState("B", OutputState.Unplugged); w.View(a);
        w.Mixer.FollowDefault(a.Id);
        Assert.Null(w.View(a).Missing);
        w.SetState("B", OutputState.Active); w.View(a);
        Assert.Equal(["A"], w.After(a, 6000).On);
    }

    [Fact]
    public void Scelta_fatta_in_Windows_viene_ricordata()
    {
        using var w = new FakeWindows("A", "B");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1); w.View(a);
        w.Assign(1, "B"); w.View(a);
        w.SetState("B", OutputState.NotPresent);
        Assert.Equal("B", w.View(a).Missing);
    }

    [Fact]
    public void Destinazione_sparita_durante_il_cambio_e_un_errore()
    {
        using var w = new FakeWindows("A", "B");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1); w.Stuck.Add(1);
        w.View(a);
        w.Mixer.Route(a.Id, "B");
        w.SetState("B", OutputState.NotPresent);
        w.View(a);
        Assert.Equal(NoticeKind.Problem, Assert.Single(w.Notices).Kind);
        w.Mixer.Route(a.Id, "B");
        Assert.Contains("non è collegata", w.Notices[1].Text);
    }

    [Fact]
    public void Muto_conserva_il_volume_e_agisce_su_tutte_le_sessioni_dell_app()
    {
        using var w = new FakeWindows("A");
        var (a, game) = (w.Add(Music), w.Add(Game));
        w.Start(1, Music); w.Start(2, Music); w.Start(3, Game);
        w.Play(1); w.Play(1); w.Play(2); w.Play(3);
        w.Mixer.SetVolume(a.Id, 0.42f);
        w.Mixer.ToggleMute(a.Id);
        Assert.All(w.Live.Where(s => s.Pid != 3), s => Assert.True(s is { Muted: true, Volume: 0.42f }));
        Assert.True(w.Live.Single(s => s.Pid == 3) is { Muted: false, Volume: 1 });
        w.Mixer.ToggleMute(a.Id);
        var v = w.View(a);
        Assert.Equal((3, 0.42f, false), (v.Sessions, v.Volume, v.Muted));
    }

    [Fact]
    public void Nuova_sessione_prende_volume_e_muto_della_riga()
    {
        using var w = new FakeWindows("A", "B");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1);
        w.Mixer.SetVolume(a.Id, 0.2f);
        w.Mixer.Route(a.Id, "B"); // su B Windows ricordava il 100%
        Assert.Equal(0.2f, w.View(a).Volume);
        w.Mixer.ToggleMute(a.Id);
        w.Stop(1);
        Assert.Equal(AppState.Closed, w.After(a, 2000).State);
        w.Start(9, Music);
        Assert.Equal(AppState.NoSession, w.After(a, 2000).State);
        w.Play(9);
        var v = w.View(a);
        Assert.Equal((AppState.Playing, 0.2f, true), (v.State, v.Volume, v.Muted));
        Assert.True(w.Live.Single() is { Volume: 0.2f, Muted: true });
    }

    [Fact]
    public void All_avvio_di_JSound_vale_lo_stato_di_Windows()
    {
        using var w = new FakeWindows("A");
        var a = w.Add(Music);
        w.Store.Update(s => s.With(a.Id, x => x with { Volume = 0.2f, Muted = true }));
        w.Start(1, Music); w.Play(1, volume: 0.7f);
        var v = w.View(a);
        Assert.Equal((0.7f, false), (v.Volume, v.Muted));
        Assert.Equal(0.7f, w.Store.Current.App(a.Id)!.Volume);
    }

    [Fact]
    public void Modifica_dal_mixer_di_Windows_viene_adottata()
    {
        using var w = new FakeWindows("A");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1);
        w.Mixer.SetVolume(a.Id, 0.5f);
        w.Live[0] = w.Live[0] with { Volume = 0.9f };
        Assert.Equal(0.9f, w.View(a).Volume);
        Assert.Equal(0.9f, w.Store.Current.App(a.Id)!.Volume);
    }

    [Fact]
    public void Scorciatoie_senza_sessione_dicono_il_motivo()
    {
        using var w = new FakeWindows("A", "B");
        var a = w.Add(Music);
        w.View(a);
        w.Mixer.ToggleMute(a.Id, true);
        w.Mixer.Cycle(a.Id, true);
        Assert.All(w.Notices, n => Assert.Contains("È chiusa", n.Text));
        w.Start(1, Music);
        w.After(a, 2000);
        w.Mixer.ToggleMute(a.Id, true);
        Assert.Contains("non ha ancora riprodotto", w.Notices[^1].Text);
    }

    [Fact]
    public void App_con_WebView_condivisa_non_sposta_le_altre()
    {
        using var w = new FakeWindows("A", "B");
        var a = w.Add(Music);
        w.Start(1, Music, shared: true); w.Play(1);
        Assert.NotNull(w.View(a).RouteBlocked);
        w.Mixer.Route(a.Id, "B");
        Assert.Empty(w.Policy);
        w.Mixer.ToggleMute(a.Id);
        Assert.True(w.View(a).Muted);
    }

    [Fact]
    public void Aggiornamento_che_cambia_cartella_ripete_l_uscita()
    {
        using var w = new FakeWindows("A", "B");
        var a = w.Add(@"C:\Chat\app-1.0.1\chat.exe");
        w.Store.Update(s => s.With(a.Id, x => x with { Output = "B" }));
        w.Start(1, @"C:\Chat\app-1.0.2\chat.exe"); w.Play(1);
        w.View(a);
        Assert.Equal(["B"], w.View(a).On);
        Assert.Equal(@"C:\Chat\app-1.0.2\chat.exe", w.Store.Current.App(a.Id)!.Path);
    }

    [Fact]
    public void Segui_la_predefinita_toglie_l_assegnazione()
    {
        using var w = new FakeWindows("A", "B");
        var a = w.Add(Music);
        w.Start(1, Music); w.Play(1);
        w.Mixer.Route(a.Id, "B"); w.View(a);
        w.Mixer.FollowDefault(a.Id);
        var v = w.View(a);
        Assert.Equal(["A"], v.On);
        Assert.False(v.Assigned);
    }

    [Fact]
    public void Uscite_uguali_hanno_un_numero_stabile()
    {
        using var w = new FakeWindows("A", "B");
        Assert.Equal([1, 2], w.Mixer.Tick().Outputs.Select(o => o.Badge));
        w.SetState("A", OutputState.Unplugged);
        Assert.Equal(2, w.Mixer.Tick().Output("B")!.Badge);
    }
}

public class IdentityTests
{
    [Theory]
    [InlineData(@"C:\Apps\Discord\app-1.0.9001\Discord.exe", @"c:\apps\discord\app-1.0.9177\discord.EXE", true)]
    [InlineData(@"C:\Program Files\WindowsApps\Music.App_1.2.0.0_x64__abc123\Music.exe", @"C:\Program Files\WindowsApps\Music.App_2.0.0.0_x64__abc123\Music.exe", true)]
    [InlineData(@"C:\Google\Chrome\chrome.exe", @"C:\Helium\chrome.exe", false)]
    [InlineData(@"C:\Program Files\WindowsApps\A_1.0_x64__p\x.exe", @"C:\Program Files\WindowsApps\B_1.0_x64__p\x.exe", false)]
    public void Stessa_app(string a, string b, bool same) => Assert.Equal(same, AppIdentity.KeyOf(a) == AppIdentity.KeyOf(b));
}
