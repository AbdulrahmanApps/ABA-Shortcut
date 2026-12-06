using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Microsoft.Win32;

namespace ABAShortcut;

public class Shortcut
{
    /// <summary>What is typed after the shortcut sign.</summary>
    public string Key { get; set; } = "";
    /// <summary>The plain text, also used for searching and previews.</summary>
    public string Text { get; set; } = "";
    /// <summary>Only present when the text has formatting.</summary>
    public List<Para>? Format { get; set; }
}

public class Data
{
    public List<Shortcut> Shortcuts { get; set; } = new();
    public string Prefix { get; set; } = "//";
    public string Language { get; set; } = "en";
    public bool Enabled { get; set; } = true;
    public bool Startup { get; set; }
    public bool Undo { get; set; }
    public bool Sound { get; set; }
    /// <summary>Program names where shortcuts stay off, separated by commas.</summary>
    public string Excluded { get; set; } = "";
    public bool Seen { get; set; }
}

/// <summary>Shortcuts live in a file next to the exe, so the app stays portable.</summary>
public static class Store
{
    const string FileName = "abashortcut.json";
    static string? Override => Environment.GetEnvironmentVariable("ABA_DATA_DIR");
    static string ExeFolder => Override ?? Path.GetDirectoryName(Environment.ProcessPath)!;
    // A second copy lives in Documents\ABA\Shortcut, so the shortcuts are found even if the exe is moved.
    static string Fallback => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ABA", "Shortcut");
    static string Older => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABA Shortcut");
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    public static Data Load()
    {
        var places = new List<string> { Path.Combine(ExeFolder, FileName) };
        if (Override == null) { places.Add(Path.Combine(Fallback, FileName)); places.Add(Path.Combine(Older, FileName)); }
        // The newest file wins, in case the exe folder became read-only.
        foreach (var file in places.Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc))
        {
            try { return Read(file); }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                // Keep a copy of an unreadable file, so nothing the person wrote is lost.
                try { File.Copy(file, file + ".damaged", true); }
                catch (Exception c) when (c is IOException or UnauthorizedAccessException) { }
            }
        }
        bool arabic = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        return new Data { Language = arabic ? "ar" : "en", Shortcuts = { new Shortcut { Key = "hello", Text = "Hello" } } };
    }

    public static Data Read(string file)
    {
        var data = JsonSerializer.Deserialize<Data>(File.ReadAllText(file), Options) ?? throw new JsonException("empty");
        data.Shortcuts ??= new();
        data.Shortcuts.RemoveAll(s => s == null || string.IsNullOrEmpty(s.Key) || string.IsNullOrEmpty(s.Text));
        foreach (var s in data.Shortcuts)
        {
            s.Format?.RemoveAll(p => p == null);
            foreach (var p in s.Format ?? [])
            {
                p.List ??= ""; p.Align ??= ""; p.Pieces ??= new();
                p.Pieces.RemoveAll(x => x?.T == null);
            }
        }
        if (string.IsNullOrWhiteSpace(data.Prefix) || data.Prefix.Length > Rules.LongestPrefix) data.Prefix = "//";
        if (data.Language != "ar") data.Language = "en";
        data.Excluded ??= "";
        return data;
    }

    public static void Write(string file, Data data)
    {
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(data, Options));
        File.Move(file + ".tmp", file, true);
    }

    public static bool Save(Data data)
    {
        bool saved = false;
        foreach (var dir in Override != null ? new[] { ExeFolder } : new[] { ExeFolder, Fallback })
        {
            try { Directory.CreateDirectory(dir); Write(Path.Combine(dir, FileName), data); saved = true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return saved;
    }
}

public static class StartWithWindows
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "ABA Shortcut";

    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(Name, false);
    }

    public static bool IsSet()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(Name) != null;
    }
}
