using Streamturn.Core;

namespace Streamturn.UI;

/// <summary>Testi del XAML. Si leggono alla creazione della finestra, che al cambio di lingua viene ricreata.</summary>
public static class Tx
{
    public static string AddApp => L.T("Aggiungi app", "Add app");
    public static string AddAnApp => L.T("Aggiungi un'app", "Add an app");
    public static string AddTip => AddAnApp + " (Ctrl+N)";
    public static string Shortcuts => L.T("Scorciatoie", "Shortcuts");
    public static string ShortcutsTip => L.T("Scorciatoie di tutte le app", "Shortcuts for all apps") + " (Ctrl+K)";
    public static string Settings => L.T("Impostazioni", "Settings");
    public static string SettingsTip => Settings + " (Ctrl+,)";
    public static string EmptyTitle => L.T("Scegli le app da collegare", "Choose the apps to connect");
    public static string EmptyHint => L.T("Queste hanno l'audio aperto adesso. Per un'app chiusa usa Aggiungi app e indica il suo eseguibile.",
        "These have audio open right now. For an app that is closed, use Add app and choose its executable.");
    public static string Outputs => L.T("Uscite", "Outputs");
    public static string Back => L.T("Torna alle app", "Back to apps");
    public static string BackTip => Back + " (Esc)";
    public static string Minimize => L.T("Riduci a icona", "Minimize");
    public static string Maximize => L.T("Ingrandisci o ripristina", "Maximize or restore");
    public static string HideTip => L.T("Chiudi: Streamturn resta nell'area di notifica", "Close: Streamturn stays in the system tray");
    public static string Hide => L.T("Chiudi la finestra", "Close the window");
}
