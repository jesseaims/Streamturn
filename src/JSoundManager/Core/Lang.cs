using System.Globalization;

namespace JSoundManager.Core;

/// <summary>
/// Lingua dell'interfaccia: italiano o inglese. Ogni testo sta accanto al codice che lo usa, nelle due versioni, così non
/// ne manca mai una. Cambiando lingua l'app ricrea la finestra: i testi già mostrati non vanno aggiornati uno per uno.
/// </summary>
public static class L
{
    public const string Italian = "it", English = "en";

    /// <summary>Si legge da qualsiasi thread; si cambia solo da quello dell'interfaccia.</summary>
    public static bool En { get; set; }
    public static string Code => En ? English : Italian;

    public static string T(string it, string en) => En ? en : it;

    /// <summary>Congiunzione per elenchi brevi, come «Cuffie e Casse».</summary>
    public static string Join(IEnumerable<string> items) => string.Join(En ? " and " : " e ", items);

    /// <summary>Al primo avvio vale la lingua di Windows: italiano se Windows è in italiano, altrimenti inglese.</summary>
    public static string FromWindows() => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == Italian ? Italian : English;
}
