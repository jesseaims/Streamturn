using System.Diagnostics;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Streamturn.Audio;

namespace Streamturn.Core;

public sealed record AppEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>Identità persistente, da AppIdentity.</summary>
    public string Key { get; init; } = "";
    /// <summary>Ultimo percorso visto: serve per l'icona.</summary>
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public float? Volume { get; init; }
    public bool? Muted { get; init; }
    /// <summary>Ultima uscita scelta da Streamturn. La conserva anche Windows, ma la perde se l'eseguibile cambia cartella.</summary>
    public string? Output { get; init; }
    public Hotkey? MuteKey { get; init; }
    public Hotkey? OutputKey { get; init; }

    public static AppEntry From(string path) => new() { Key = AppIdentity.KeyOf(path), Path = path, Name = NameOf(path) };

    public static string NameOf(string path)
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(path);
            foreach (var name in new[] { v.FileDescription, v.ProductName })
                if (name?.Trim() is { Length: > 0 and <= 60 } s) return s;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return System.IO.Path.GetFileNameWithoutExtension(path);
    }
}

/// <summary>Uscita già vista. Enabled decide solo se compare in Streamturn: in Windows il dispositivo resta com'è.</summary>
public sealed record DevicePref(string Id, string Name, OutputKind Kind, bool Enabled = true);

public sealed record Settings
{
    public IReadOnlyList<AppEntry> Apps { get; init; } = [];
    public IReadOnlyList<DevicePref> Devices { get; init; } = [];
    /// <summary>Riquadro sullo schermo quando si usa una scorciatoia.</summary>
    public bool ShowFeedback { get; init; } = true;
    public bool TrayExplained { get; init; }
    /// <summary>«it» o «en». Assente nei file delle versioni precedenti, che restano in italiano.</summary>
    public string? Language { get; init; }

    public AppEntry? App(Guid id) => Apps.FirstOrDefault(a => a.Id == id);
    public Settings With(Guid id, Func<AppEntry, AppEntry> change) => this with { Apps = [.. Apps.Select(a => a.Id == id ? change(a) : a)] };
}

/// <summary>
/// Preferenze in un file JSON locale. Il valore corrente è immutabile, quindi ogni thread lo legge senza blocchi; il
/// salvataggio sostituisce il file in un solo passo e tiene una copia del precedente.
/// </summary>
public sealed class SettingsStore : IDisposable
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, Converters = { new JsonStringEnumConverter() }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _file;
    private readonly Lock _gate = new(), _disk = new();
    private readonly Timer _timer;
    private volatile Settings _current;
    private bool _dirty;

    public Settings Current => _current;
    /// <summary>Problema da riferire all'utente: file illeggibile o salvataggio non riuscito.</summary>
    public string? Problem => _damaged ? L.T("Il file delle preferenze era danneggiato. Ne è stata conservata una copia.", "The preferences file was damaged. A copy of it has been kept.")
        : _saveError is { } e ? L.T("Impossibile salvare le preferenze: ", "Could not save preferences: ") + e : null;
    private bool _damaged;
    private string? _saveError;
    /// <summary>Non c'era nessun file delle preferenze: è il primo avvio.</summary>
    public bool Fresh { get; private set; }

    public SettingsStore(string folder)
    {
        Directory.CreateDirectory(folder);
        _file = Path.Combine(folder, "config.json");
        _current = Load();
        _timer = new(_ => Save());
    }

    public void Update(Func<Settings, Settings> change)
    {
        lock (_gate)
        {
            var next = change(_current);
            if (ReferenceEquals(next, _current)) return;
            _current = next;
            _dirty = true;
        }
        _timer.Change(400, Timeout.Infinite); // un trascinamento del cursore diventa un solo salvataggio
    }

    public void Save()
    {
        lock (_disk)
        {
            Settings s;
            lock (_gate) { if (!_dirty) return; _dirty = false; s = _current; }
            try
            {
                var temp = _file + ".tmp";
                using (var f = new FileStream(temp, FileMode.Create)) { JsonSerializer.Serialize(f, s, Json); f.Flush(true); }
                if (File.Exists(_file)) File.Replace(temp, _file, _file + ".bak"); else File.Move(temp, _file);
                _saveError = null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                lock (_gate) _dirty = true;
                _saveError = ex.Message;
            }
        }
    }

    private Settings Load()
    {
        foreach (var file in new[] { _file, _file + ".bak" })
        {
            if (!File.Exists(file)) continue;
            try
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(file), Json);
                if (s is { Apps: not null, Devices: not null } && s.Apps.All(a => a is { Key.Length: > 0, Path: not null, Name: not null }) && s.Devices.All(d => d is { Id: not null, Name: not null })) return s;
                throw new JsonException("contenuto non valido");
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                _damaged = true;
                if (file == _file) try { File.Copy(file, $"{_file}.danneggiato", true); File.Delete(file); } catch (IOException) { }
            }
        }
        Fresh = !_damaged && !File.Exists(_file + ".bak");
        return new();
    }

    public void Dispose() { _timer.Dispose(); Save(); }
}
