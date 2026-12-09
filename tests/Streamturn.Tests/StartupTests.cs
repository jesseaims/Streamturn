using System.IO;
using Microsoft.Win32;
using Streamturn.Core;

namespace Streamturn.Tests;

/// <summary>Passaggio da JSound Manager a Streamturn: la voce di avvio, su una chiave di prova e mai su quella vera.</summary>
public sealed class StartupTests : IDisposable
{
    private readonly string _root = @"Software\Streamturn.Tests\" + Guid.NewGuid().ToString("N");
    private readonly string _previous = Startup.Root;
    private static readonly byte[] Disabled = [3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8], Enabled = [2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    public StartupTests() => Startup.Root = _root;

    public void Dispose()
    {
        Startup.Root = _previous;
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Streamturn.Tests", false);
    }

    private RegistryKey Run() => Registry.CurrentUser.CreateSubKey(_root + @"\Run");
    private RegistryKey Approved() => Registry.CurrentUser.CreateSubKey(_root + @"\Explorer\StartupApproved\Run");
    private string[] Names() { using var k = Run(); return k.GetValueNames().Order().ToArray(); }

    [Fact]
    public void La_voce_di_JSound_Manager_diventa_Streamturn_e_punta_al_nuovo_EXE()
    {
        using (var k = Run()) k.SetValue("JSoundManager", @"""C:\Vecchio\JSoundManager.exe"" --tray");
        Startup.Repair();
        Assert.Equal(["Streamturn"], Names());
        using (var k = Run()) Assert.Equal(Startup.Command, k.GetValue("Streamturn"));
        Assert.Equal(StartupState.On, Startup.Read());
    }

    [Fact]
    public void Resta_disattivata_se_era_disattivata_in_Gestione_attivita()
    {
        using (var k = Run()) k.SetValue("JSoundManager", "x");
        using (var a = Approved()) a.SetValue("JSoundManager", Disabled, RegistryValueKind.Binary);
        Startup.Repair();
        using (var a = Approved())
        {
            Assert.Equal(Disabled, a.GetValue("Streamturn"));
            Assert.Null(a.GetValue("JSoundManager"));
        }
        Assert.Equal(StartupState.Blocked, Startup.Read());
    }

    [Fact]
    public void Ripetere_la_migrazione_non_cambia_nulla()
    {
        using (var k = Run()) k.SetValue("JSoundManager", "x");
        using (var a = Approved()) a.SetValue("JSoundManager", Enabled, RegistryValueKind.Binary);
        Startup.Repair();
        Startup.Repair();
        Startup.Repair();
        Assert.Equal(["Streamturn"], Names());
        using var ap = Approved();
        Assert.Equal(["Streamturn"], ap.GetValueNames());
        Assert.Equal(StartupState.On, Startup.Read());
    }

    [Fact]
    public void Con_entrambe_le_voci_ne_resta_una_sola_e_vince_lo_stato_di_Streamturn()
    {
        using (var k = Run()) { k.SetValue("JSoundManager", "vecchio"); k.SetValue("Streamturn", "nuovo"); }
        using (var a = Approved()) { a.SetValue("JSoundManager", Disabled, RegistryValueKind.Binary); a.SetValue("Streamturn", Enabled, RegistryValueKind.Binary); }
        Startup.Repair();
        Assert.Equal(["Streamturn"], Names());
        Assert.Equal(StartupState.On, Startup.Read());
    }

    [Fact]
    public void Senza_voce_non_ne_crea_una()
    {
        using (var k = Run()) k.SetValue("Altro", "y");
        Startup.Repair();
        Assert.Equal(["Altro"], Names());
        Assert.Equal(StartupState.Off, Startup.Read());
    }

    [Fact]
    public void Attivare_e_disattivare_toglie_anche_la_vecchia_voce()
    {
        using (var k = Run()) k.SetValue("JSoundManager", "x");
        Assert.Null(Startup.Set(true));
        Assert.Equal(["Streamturn"], Names());
        Assert.Null(Startup.Set(false));
        Assert.Empty(Names());
    }

    [Fact]
    public void Nome_dell_istanza_uguale_a_quello_di_JSound_Manager()
    {
        var real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JSoundManager");
        Assert.Equal("JSoundManager", Legacy.InstanceName(real));
        // Come la 1.1.0 con --data: «JSoundManager.» e i primi 16 caratteri dello SHA-256 della cartella in minuscolo.
        var other = Path.Combine(Path.GetTempPath(), "Prova", "JSoundManager");
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(other.ToLowerInvariant())))[..16];
        Assert.Equal("JSoundManager." + hash, Legacy.InstanceName(other));
    }
}
