using System.IO;
using System.Security;
using Microsoft.Win32;

namespace Streamturn.Core;

public enum StartupState { Off, On, Blocked }

/// <summary>«Avvia con Windows»: una voce nella chiave Run dell'utente, senza diritti di amministratore.</summary>
public static class Startup
{
    /// <summary>Il nome della voce fino alla 1.1.0, quando l'app si chiamava JSound Manager.</summary>
    public const string LegacyName = "JSoundManager";
    public const string Name = "Streamturn";

    /// <summary>
    /// Sotto HKCU. Le prove la spostano con STREAMTURN_TEST_REGISTRY, così non toccano mai la vera chiave Run dell'utente.
    /// </summary>
    internal static string Root { get; set; } = Environment.GetEnvironmentVariable("STREAMTURN_TEST_REGISTRY") is { Length: > 0 } r ? r : @"Software\Microsoft\Windows\CurrentVersion";
    private static string Run => Root + @"\Run";
    private static string Approved => Root + @"\Explorer\StartupApproved\Run";

    internal static string Command => $"\"{Environment.ProcessPath}\" --tray";

    public static StartupState Read()
    {
        using var run = Registry.CurrentUser.OpenSubKey(Run);
        if (run?.GetValue(Name) is not string) return StartupState.Off;
        // Gestione attività non toglie la voce: la segna come disattivata, con il primo byte dispari.
        using var approved = Registry.CurrentUser.OpenSubKey(Approved);
        return approved?.GetValue(Name) is byte[] { Length: > 0 } b && b[0] % 2 == 1 ? StartupState.Blocked : StartupState.On;
    }

    /// <summary>Restituisce null se riuscito, altrimenti il motivo.</summary>
    public static string? Set(bool on)
    {
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(Run);
            if (on) run.SetValue(Name, Command); else run.DeleteValue(Name, false);
            run.DeleteValue(LegacyName, false);
            using var approved = Registry.CurrentUser.OpenSubKey(Approved, true);
            approved?.DeleteValue(Name, false);
            approved?.DeleteValue(LegacyName, false);
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException) { return L.T("Windows non ha permesso la modifica: ", "Windows did not allow the change: ") + ex.Message; }
    }

    /// <summary>
    /// Porta la voce di JSound Manager su Streamturn e, se l'EXE è stato spostato o rinominato, aggiorna il percorso.
    /// Non crea mai una voce che non c'era. Si può ripetere: alla seconda volta non cambia nulla.
    /// </summary>
    public static void Repair()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(Run, true);
            if (run is null) return;
            if (run.GetValue(LegacyName) is string)
            {
                using var approved = Registry.CurrentUser.OpenSubKey(Approved, true);
                // Chi aveva disattivato l'avvio da Gestione attività lo ritrova disattivato.
                if (approved?.GetValue(LegacyName) is byte[] state && approved.GetValue(Name) is null) approved.SetValue(Name, state, RegistryValueKind.Binary);
                if (run.GetValue(Name) is null) run.SetValue(Name, Command);
                run.DeleteValue(LegacyName, false);
                approved?.DeleteValue(LegacyName, false);
            }
            if (run.GetValue(Name) is string old && old != Command) run.SetValue(Name, Command);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException) { }
    }
}
