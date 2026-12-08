using System.Text.RegularExpressions;

namespace JSoundManager.Core;

/// <summary>
/// Identità che resta uguale quando l'app si chiude, si riapre o si aggiorna. È il percorso completo dell'eseguibile,
/// non il solo nome: due browser diversi possono chiamarsi entrambi chrome.exe. Le parti del percorso che
/// cambiano a ogni versione (app dello Store, cartelle «app-1.2.3» di Discord e simili) vengono tolte.
/// </summary>
public static partial class AppIdentity
{
    public static string KeyOf(string path)
    {
        path = path.Replace('/', '\\');
        if (StorePath().Match(path) is { Success: true } store)
            return $"store:{store.Groups[1].Value}_{store.Groups[2].Value}\\{store.Groups[3].Value}".ToLowerInvariant();
        return ("exe:" + VersionFolder().Replace(path, @"\app-*\")).ToLowerInvariant();
    }

    // …\WindowsApps\Nome_1.2.3.0_x64__editore\cartella\app.exe
    [GeneratedRegex(@"\\WindowsApps\\([^\\_]+)_[^\\]*__([^\\]+)\\(.+)$", RegexOptions.IgnoreCase)] private static partial Regex StorePath();
    [GeneratedRegex(@"\\app-\d+(\.\d+)+[^\\]*\\", RegexOptions.IgnoreCase)] private static partial Regex VersionFolder();
}
