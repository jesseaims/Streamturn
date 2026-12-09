using System.IO;
using System.Security;
using Microsoft.Win32;

namespace JSoundManager.Core;

public enum StartupState { Off, On, Blocked }

/// <summary>«Avvia con Windows»: una voce nella chiave Run dell'utente, senza diritti di amministratore.</summary>
public static class Startup
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "JSoundManager";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private static string Command => $"\"{Environment.ProcessPath}\" --tray";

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
            using var approved = Registry.CurrentUser.OpenSubKey(Approved, true);
            approved?.DeleteValue(Name, false);
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException) { return L.T("Windows non ha permesso la modifica: ", "Windows did not allow the change: ") + ex.Message; }
    }

    /// <summary>Se l'EXE è stato spostato, la voce esistente va aggiornata. Non ne crea una nuova.</summary>
    public static void Repair()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(Run, true);
            if (run?.GetValue(Name) is string old && old != Command) run.SetValue(Name, Command);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException) { }
    }
}
