using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Streamturn.Core;

/// <summary>
/// Nomi interni rimasti da JSound Manager (fino alla 1.1.0). Non si vedono nell'interfaccia, ma cambiarli romperebbe le
/// installazioni esistenti: con la stessa cartella Streamturn ritrova preferenze, app, uscite e scorciatoie, e con lo stesso
/// nome dell'istanza la vecchia e la nuova versione non possono girare insieme. Se ne parte una mentre l'altra è attiva,
/// apre la finestra di quella già attiva.
/// </summary>
public static class Legacy
{
    private const string Name = "JSoundManager";

    /// <summary>
    /// %LOCALAPPDATA%\JSoundManager. Le prove cambiano la base con STREAMTURN_TEST_ROOT, per simulare un'installazione
    /// esistente senza toccare quella vera.
    /// </summary>
    public static string DataFolder => Path.Combine(Environment.GetEnvironmentVariable("STREAMTURN_TEST_ROOT") is { Length: > 0 } r ? r
        : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);

    /// <summary>Nome del mutex e, con «.Show», dell'evento che apre la finestra. Identico a quello della 1.1.0.</summary>
    public static string InstanceName(string folder)
    {
        var real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);
        if (string.Equals(Path.GetFullPath(folder).TrimEnd('\\'), real, StringComparison.OrdinalIgnoreCase)) return Name;
        return Name + "." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(folder).ToLowerInvariant())))[..16];
    }
}
