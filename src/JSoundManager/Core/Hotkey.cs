using System.Runtime.InteropServices;
using System.Text;

namespace JSoundManager.Core;

[Flags] public enum Mod { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 } // valori di RegisterHotKey

public enum HotkeyAction { Mute, Output }

public sealed record Hotkey(Mod Modifiers, int Key)
{
    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(Mod.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(Mod.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(Mod.Shift)) parts.Add(L.T("Maiusc", "Shift"));
        if (Modifiers.HasFlag(Mod.Win)) parts.Add("Win");
        parts.Add(KeyName(Key));
        return string.Join(" + ", parts);
    }

    /// <summary>Null se la combinazione è accettabile. Un tasto di scrittura da solo verrebbe tolto a tutti i programmi.</summary>
    public string? Invalid()
    {
        bool alone = Key is >= 0x70 and <= 0x87 or 0x13 or 0x91 or >= 0xA6 and <= 0xB7; // F1–F24, Pausa, Bloc Scorr, tasti multimediali
        return alone || (Modifiers & (Mod.Ctrl | Mod.Alt | Mod.Win)) != 0 ? null : L.T("Aggiungi Ctrl, Alt o Win, oppure usa un tasto funzione", "Add Ctrl, Alt or Win, or use a function key");
    }

    public static bool IsModifier(int key) => key is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5;

    private static string KeyName(int key)
    {
        switch (key)
        {
            case >= 0x70 and <= 0x87: return "F" + (key - 0x6F);
            case >= 0x60 and <= 0x69: return "Num " + (key - 0x60);
            case 0x6A: return "Num *"; case 0x6B: return "Num +"; case 0x6D: return "Num -"; case 0x6E: return "Num ."; case 0x6F: return "Num /";
            case 0x13: return L.T("Pausa", "Pause"); case 0x91: return L.T("Bloc Scorr", "Scroll Lock"); case 0x20: return L.T("Spazio", "Space"); case 0x0D: return L.T("Invio", "Enter"); case 0x09: return "Tab";
            case 0x21: return L.T("Pag su", "Page Up"); case 0x22: return L.T("Pag giù", "Page Down"); case 0x23: return L.T("Fine", "End"); case 0x24: return L.T("Inizio", "Home"); case 0x2D: return "Ins"; case 0x2E: return L.T("Canc", "Del");
            case 0x25: return "←"; case 0x26: return "↑"; case 0x27: return "→"; case 0x28: return "↓";
            case 0xAD: return L.T("Muto", "Mute"); case 0xAE: return L.T("Volume giù", "Volume Down"); case 0xAF: return L.T("Volume su", "Volume Up");
            case 0xB0: return L.T("Brano successivo", "Next Track"); case 0xB1: return L.T("Brano precedente", "Previous Track"); case 0xB2: return "Stop"; case 0xB3: return L.T("Play/Pausa", "Play/Pause");
        }
        uint c = MapVirtualKey((uint)key, 2) & 0x7FFFFFFF;
        if (c > 32) return char.ToUpperInvariant((char)c).ToString();
        var name = new StringBuilder(40);
        return GetKeyNameText((int)(MapVirtualKey((uint)key, 0) << 16), name, name.Capacity) > 0 ? name.ToString() : L.T("Tasto ", "Key ") + key;
    }

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] private static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetKeyNameTextW")] private static extern int GetKeyNameText(int l, StringBuilder text, int size);
}

/// <summary>Registrazione presso Windows: separata per poter simulare i rifiuti nei test.</summary>
public interface IHotkeyRegistrar
{
    /// <summary>0 se riuscita, altrimenti il codice d'errore di Windows.</summary>
    int Register(int id, Hotkey key);
    void Unregister(int id);
}

/// <summary>Tiene allineate le scorciatoie registrate in Windows e quelle salvate. Si usa solo dal thread dell'interfaccia.</summary>
public sealed class Hotkeys(SettingsStore store, IHotkeyRegistrar windows)
{
    private readonly Dictionary<int, (Guid App, HotkeyAction Action, Hotkey Key)> _active = [];
    private readonly Dictionary<(Guid, HotkeyAction), string> _problems = [];
    private int _next = 1;

    public event Action<Guid, HotkeyAction>? Pressed;

    public static Hotkey? Get(AppEntry a, HotkeyAction action) => action == HotkeyAction.Mute ? a.MuteKey : a.OutputKey;
    /// <summary>Motivo per cui una scorciatoia salvata adesso non funziona.</summary>
    public string? Problem(Guid app, HotkeyAction action) => _problems.GetValueOrDefault((app, action));
    public bool AnyProblem => _problems.Count > 0;

    /// <summary>Registra tutto ciò che è salvato. Le combinazioni rifiutate restano salvate, con il loro problema.</summary>
    public void Resume()
    {
        Suspend();
        _problems.Clear();
        foreach (var a in store.Current.Apps)
            foreach (var action in Enum.GetValues<HotkeyAction>())
                if (Get(a, action) is { } key && TryRegister(a.Id, action, key) is { } why) _problems[(a.Id, action)] = why;
    }

    /// <summary>Libera tutte le combinazioni: serve anche mentre l'utente ne sta premendo una nuova.</summary>
    public void Suspend()
    {
        foreach (int id in _active.Keys) windows.Unregister(id);
        _active.Clear();
    }

    /// <summary>Assegna o toglie (null) una scorciatoia. Restituisce il motivo del rifiuto; in quel caso resta la precedente.</summary>
    public string? Assign(Guid app, HotkeyAction action, Hotkey? key)
    {
        string? why = null;
        if (key is not null)
        {
            why = key.Invalid();
            foreach (var a in store.Current.Apps)
                foreach (var other in Enum.GetValues<HotkeyAction>())
                    if (why is null && Get(a, other) == key && (a.Id, other) != (app, action))
                        why = L.T($"Già usata per «{Label(other)}»", $"Already used for “{Label(other)}”") + (a.Id == app ? "" : L.T(" di ", " in ") + a.Name);
            if (why is null)
            {
                // Si prova davvero, con le altre sospese, prima di salvare.
                Suspend();
                why = TryRegister(app, action, key);
            }
        }
        if (why is null) store.Update(s => s.With(app, a => action == HotkeyAction.Mute ? a with { MuteKey = key } : a with { OutputKey = key }));
        Resume();
        return why;
    }

    public void OnPressed(int id) { if (_active.TryGetValue(id, out var h)) Pressed?.Invoke(h.App, h.Action); }

    public static string Label(HotkeyAction action) => action == HotkeyAction.Mute ? L.T("Attiva o disattiva mute", "Mute or unmute") : L.T("Cambia uscita audio", "Switch audio output");

    private string? TryRegister(Guid app, HotkeyAction action, Hotkey key)
    {
        int id = _next = _next % 0xBFFF + 1; // intervallo riservato alle applicazioni
        int error = windows.Register(id, key);
        if (error == 0) { _active[id] = (app, action, key); return null; }
        return error == 1409 ? key + L.T(" è già usata da Windows o da un altro programma", " is already used by Windows or another program") : L.T($"Windows non accetta {key} (errore {error})", $"Windows does not accept {key} (error {error})");
    }
}
