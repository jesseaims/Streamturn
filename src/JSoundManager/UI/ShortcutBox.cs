using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using JSoundManager.Core;

namespace JSoundManager.UI;

/// <summary>Campo di una scorciatoia: si preme, si digita la combinazione, e Windows la conferma o la rifiuta subito.</summary>
public sealed class ShortcutBox : StackPanel
{
    private readonly Hotkeys _hotkeys;
    private readonly Guid _app;
    private readonly HotkeyAction _action;
    private readonly Button _field = new() { Style = Ui.Style("Field") };
    private readonly Button _clear = new() { Style = Ui.Style("Icon"), Content = new Glyph("Close"), Margin = new(8, 0, 0, 0) };
    private readonly TextBlock _note = new() { Style = Ui.Style("Hint"), Margin = new(0, 8, 0, 0) };
    private readonly HookProc _proc;
    private nint _hook;
    private bool _recording;
    private string? _refused;

    public event Action? Changed;

    public ShortcutBox(Hotkeys hotkeys, Guid app, string appName, HotkeyAction action)
    {
        (_hotkeys, _app, _action) = (hotkeys, app, action);
        _proc = OnKey;
        var label = Hotkeys.Label(action);
        Children.Add(new TextBlock { Style = Ui.Style("Hint"), Text = label, Margin = new(0, 0, 0, 8) });
        var line = new DockPanel();
        DockPanel.SetDock(_clear, Dock.Right);
        line.Children.Add(_clear);
        line.Children.Add(_field);
        (_field.TabIndex, _clear.TabIndex) = (0, 1);
        KeyboardNavigation.SetTabNavigation(line, KeyboardNavigationMode.Local);
        Children.Add(line);
        Children.Add(_note);
        AutomationProperties.SetLiveSetting(_note, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_clear, L.T($"Rimuovi la scorciatoia «{label}» di {appName}", $"Remove the “{label}” shortcut for {appName}"));
        _clear.ToolTip = L.T("Rimuovi la scorciatoia", "Remove shortcut");
        _field.Click += (_, _) => { if (!_recording) Record(); };
        _field.LostKeyboardFocus += (_, _) => Stop();
        Unloaded += (_, _) => Stop();
        _clear.Click += (_, _) => { _refused = _hotkeys.Assign(_app, _action, null); _field.Focus(); Changed?.Invoke(); };
        _name = $"{label}, {appName}";
    }
    private readonly string _name;

    public void FocusField() => _field.Focus();

    public void Show(AppEntry entry)
    {
        if (_recording) return;
        var key = Hotkeys.Get(entry, _action);
        _field.Content = key is { } k ? Ui.Keycaps(k.ToString()) : new TextBlock { Text = L.T("Assegna una combinazione", "Assign a key combination"), Margin = new(4, 0, 0, 0) };
        _field.Foreground = Ui.Brush(key is null ? "Muted" : "Text");
        _clear.Visibility = key is null ? Visibility.Hidden : Visibility.Visible;
        Note(_refused ?? _hotkeys.Problem(_app, _action), true);
        AutomationProperties.SetName(_field, $"{_name}: {key?.ToString() ?? L.T("nessuna scorciatoia", "no shortcut")}");
    }

    private void Record()
    {
        _recording = true;
        _refused = null;
        _hotkeys.Suspend(); // altrimenti le combinazioni già in uso agirebbero invece di arrivare qui
        _field.Content = new TextBlock { Text = L.T("Premi la combinazione", "Press the key combination"), Margin = new(4, 0, 0, 0) };
        _field.Foreground = Ui.Brush("Text");
        _field.BorderBrush = Ui.Brush("Text");
        Note(L.T("Esc per annullare", "Esc to cancel"), false);
        _hook = SetWindowsHookEx(13, _proc, GetModuleHandle(null), 0);
    }

    private void Stop()
    {
        if (!_recording) return;
        End();
        _hotkeys.Resume();
        Changed?.Invoke();
    }

    private void End()
    {
        _recording = false;
        _field.ClearValue(Control.BorderBrushProperty);
        if (_hook != 0) UnhookWindowsHookEx(_hook);
        _hook = 0;
    }

    /// <summary>
    /// Solo durante la registrazione si leggono i tasti prima di Windows: una combinazione che appartiene a un altro programma
    /// andrebbe direttamente a quello, e qui non si potrebbe segnalare il conflitto.
    /// </summary>
    private nint OnKey(int code, nint message, nint data)
    {
        if (code < 0 || !_recording || message is not (0x100 or 0x104)) return CallNextHookEx(0, code, message, data);
        int key = Marshal.ReadInt32(data);
        var mods = Modifiers();
        if (Hotkey.IsModifier(key)) return CallNextHookEx(0, code, message, data);
        if (key == 0x09 && (mods & ~Mod.Shift) == 0) { Dispatcher.BeginInvoke(Stop); return CallNextHookEx(0, code, message, data); } // Tab sposta il fuoco
        _recording = false; // il resto avviene fuori dall'hook, che deve rispondere subito
        Dispatcher.BeginInvoke(() =>
        {
            End();
            if (key == 0x1B && mods == Mod.None) _hotkeys.Resume();
            else _refused = _hotkeys.Assign(_app, _action, new(mods, key));
            // Senza un altro tasto in mezzo, rilasciare Win o Alt aprirebbe Start o il menu della finestra.
            if ((mods & (Mod.Win | Mod.Alt)) != 0) { keybd_event(0xE8, 0, 0, 0); keybd_event(0xE8, 0, 2, 0); }
            Changed?.Invoke();
        });
        return 1;
    }

    private void Note(string? text, bool problem)
    {
        _note.Text = text ?? "";
        _note.Foreground = Ui.Brush(problem ? "Negative" : "Muted");
        _note.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static Mod Modifiers()
    {
        bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
        return (Down(0x11) ? Mod.Ctrl : 0) | (Down(0x12) ? Mod.Alt : 0) | (Down(0x10) ? Mod.Shift : 0) | (Down(0x5B) || Down(0x5C) ? Mod.Win : 0);
    }

    private delegate nint HookProc(int code, nint message, nint data);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")] private static extern nint SetWindowsHookEx(int type, HookProc proc, nint module, int thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, int flags, nint extra);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")] private static extern nint GetModuleHandle(string? name);
}
