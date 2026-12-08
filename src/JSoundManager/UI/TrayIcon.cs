using System.Runtime.InteropServices;
using System.Windows.Interop;
using JSoundManager.Core;

namespace JSoundManager.UI;

/// <summary>Icona nell'area di notifica e finestra nascosta che riceve le scorciatoie globali, come in JConfigs.</summary>
public sealed class TrayIcon : IHotkeyRegistrar, IDisposable
{
    private const int Callback = 0x8001;
    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly HwndSource _source;
    private nint _icon;
    private bool _added;

    public event Action? Open, Menu;
    public event Action<int>? HotkeyPressed;

    public TrayIcon()
    {
        // Finestra di primo livello mai mostrata: quelle «solo messaggi» non sanno quando Explorer riparte.
        _source = new(new HwndSourceParameters("JSoundManager.Tray") { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80 });
        _source.AddHook(Hook);
        Load();
        Send();
    }

    /// <summary>Serve prima di aprire il menu, che altrimenti non si chiuderebbe cliccando altrove.</summary>
    public void Foreground() => SetForegroundWindow(_source.Handle);

    public void Notify(string title, string text)
    {
        var d = Data();
        (d.Flags, d.InfoTitle, d.Info, d.InfoFlags, d.BalloonIcon) = (0x10, title, text, 0x84, _icon); // icona dell'app, rispetta «Non disturbare»
        Shell_NotifyIcon(1, ref d);
    }

    // MOD_NOREPEAT: tenendo premuto arriva un solo messaggio.
    public int Register(int id, Hotkey key) => RegisterHotKey(_source.Handle, id, (int)key.Modifiers | 0x4000, key.Key) ? 0 : Marshal.GetLastWin32Error() is var e && e != 0 ? e : -1;
    public void Unregister(int id) => UnregisterHotKey(_source.Handle, id);

    private void Send()
    {
        var d = Data();
        d.Flags = 0x1 | 0x2 | 0x4 | 0x80;
        if (_added && Shell_NotifyIcon(1, ref d)) return;
        _added = Shell_NotifyIcon(0, ref d);
        d.Version = 4;
        if (_added) Shell_NotifyIcon(4, ref d);
    }

    private NotifyData Data() => new() { Size = Marshal.SizeOf<NotifyData>(), Hwnd = _source.Handle, Id = 1, Message = Callback, Icon = _icon, Tip = "JSound Manager", Info = "", InfoTitle = "" };

    /// <summary>Sceglie nell'ICO la misura adatta alla scala dello schermo.</summary>
    private void Load()
    {
        int size = GetSystemMetricsForDpi(49, GetDpiForWindow(_source.Handle));
        using var s = System.Windows.Application.GetResourceStream(new("/JSoundManager;component/Assets/jsound.ico", UriKind.Relative)).Stream;
        var ico = new byte[s.Length];
        s.ReadExactly(ico);
        int Width(int i) => ico[6 + 16 * i] is 0 ? 256 : ico[6 + 16 * i];
        int count = BitConverter.ToUInt16(ico, 4);
        int best = Enumerable.Range(0, count).Where(i => Width(i) >= size).DefaultIfEmpty(0).MinBy(Width);
        int length = BitConverter.ToInt32(ico, 6 + 16 * best + 8), offset = BitConverter.ToInt32(ico, 6 + 16 * best + 12);
        if (_icon != 0) DestroyIcon(_icon);
        _icon = CreateIconFromResourceEx(ico[offset..(offset + length)], length, true, 0x30000, size, size, 0);
    }

    private nint Hook(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        switch (msg)
        {
            case Callback:
                switch ((int)l & 0xFFFF)
                {
                    case 0x400 or 0x401: Open?.Invoke(); break; // clic o Invio
                    case 0x7B: Menu?.Invoke(); break;           // menu contestuale
                }
                handled = true;
                break;
            case 0x312: HotkeyPressed?.Invoke((int)w); handled = true; break;
            case 0x2E0: Load(); Send(); break; // scala del monitor cambiata
            default:
                if (msg == TaskbarCreated) { _added = false; Send(); } // Explorer riavviato
                break;
        }
        return 0;
    }

    public void Dispose()
    {
        var d = Data();
        Shell_NotifyIcon(2, ref d);
        _source.Dispose();
        DestroyIcon(_icon);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyData
    {
        public int Size; public nint Hwnd; public int Id, Flags, Message; public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public int InfoFlags; public Guid Guid; public nint BalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(int message, ref NotifyData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint hwnd, int id, int modifiers, int key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll")] private static extern nint CreateIconFromResourceEx(byte[] bits, int size, bool icon, int version, int w, int h, int flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
}
