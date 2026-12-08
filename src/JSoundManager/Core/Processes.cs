using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace JSoundManager.Core;

/// <param name="Shared">
/// L'audio esce da un eseguibile condiviso fra app diverse (WebView2). Volume e muto restano per sessione, mentre
/// l'uscita vale per tutto l'eseguibile: cambiarla sposterebbe anche le altre app.
/// </param>
public sealed record AppProcess(string Key, string Path, bool Shared = false);

public interface IProcesses
{
    /// <summary>App a cui appartiene un processo; null se Windows non lo rivela.</summary>
    AppProcess? Of(int pid);
    /// <summary>Processi aperti dell'app con quella chiave.</summary>
    IReadOnlyList<int> Running(string key, string fileName);
}

public sealed class Processes : IProcesses
{
    private const string WebView = "msedgewebview2.exe";
    private readonly Dictionary<int, (long Born, AppProcess? App)> _known = [];

    public AppProcess? Of(int pid)
    {
        if (Read(pid) is not { } p) return null;
        // Un pid può essere riassegnato: vale solo con lo stesso istante di nascita.
        if (_known.TryGetValue(pid, out var k) && k.Born == p.Born) return k.App;
        if (_known.Count > 500) _known.Clear();
        var app = IsWebView(p.Path) ? Host(pid, p.Born) : new AppProcess(AppIdentity.KeyOf(p.Path), p.Path);
        _known[pid] = (p.Born, app);
        return app;
    }

    public IReadOnlyList<int> Running(string key, string fileName)
    {
        var list = new List<int>();
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(fileName)))
            using (p) if (Of(p.Id) is { } app && app.Key == key) list.Add(p.Id);
        return list;
    }

    /// <summary>
    /// Risale dai processi WebView2 all'app che li ha aperti. Solo per WebView2: un launcher come Steam è il genitore
    /// dei giochi, ma non sono la stessa app.
    /// </summary>
    private static AppProcess? Host(int pid, long born)
    {
        var parents = Parents();
        for (int i = 0; i < 8 && parents.TryGetValue(pid, out int parent); i++)
        {
            // Se il «genitore» è nato dopo, quello vero è chiuso e il suo pid è passato ad altri.
            if (Read(parent) is not { } p || p.Born > born) return null;
            if (!IsWebView(p.Path)) return new(AppIdentity.KeyOf(p.Path), p.Path, true);
            (pid, born) = (parent, p.Born);
        }
        return null;
    }

    private static bool IsWebView(string path) => Path.GetFileName(path).Equals(WebView, StringComparison.OrdinalIgnoreCase);

    private static (string Path, long Born)? Read(int pid)
    {
        var h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION: basta anche per app avviate come amministratore
        if (h == 0) return null;
        try
        {
            var text = new StringBuilder(1024);
            int size = text.Capacity;
            if (!GetExitCodeProcess(h, out int code) || code != 259) return null; // già terminato
            if (!GetProcessTimes(h, out long born, out _, out _, out _) || !QueryFullProcessImageName(h, 0, text, ref size)) return null;
            return (text.ToString(), born);
        }
        finally { CloseHandle(h); }
    }

    private static Dictionary<int, int> Parents()
    {
        var map = new Dictionary<int, int>();
        var snap = CreateToolhelp32Snapshot(2, 0);
        if (snap == -1) return map;
        try
        {
            var e = new Entry { Size = Marshal.SizeOf<Entry>() };
            for (bool ok = Process32First(snap, ref e); ok; ok = Process32Next(snap, ref e)) map[e.Pid] = e.Parent;
        }
        finally { CloseHandle(snap); }
        return map;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public int Size, Usage, Pid; public nint Heap; public int Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string File;
    }

    [DllImport("kernel32.dll")] private static extern nint OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(nint h, out int code);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(nint h, out long born, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")] private static extern bool QueryFullProcessImageName(nint h, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] private static extern nint CreateToolhelp32Snapshot(int flags, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] private static extern bool Process32First(nint snap, ref Entry e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] private static extern bool Process32Next(nint snap, ref Entry e);
}
