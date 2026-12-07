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
    /// <summary>Whether the clipboard history is recording.</summary>
    public bool ClipEnabled { get; set; } = true;
    /// <summary>How long copied items are kept: hour, day, week, month or never.</summary>
    public string ClipKeep { get; set; } = "day";
}

/// <summary>Shortcuts live in a file next to the exe, so the app stays portable.</summary>
public static class Store
{
    const string FileName = "abashortcut.json";
    static string? Override => Environment.GetEnvironmentVariable("ABA_DATA_DIR");
    // The one place shortcuts are saved: Documents\ABA\Shortcuts.
    internal static string Home => Override ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ABA", "Shortcuts");
    // Older locations are only read, once, to bring shortcuts over from earlier versions.
    static IEnumerable<string> Older()
    {
        if (Override != null) yield break;
        yield return Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, FileName);
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ABA", "Shortcut", FileName);
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABA Shortcut", FileName);
    }
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    public static Data Load()
    {
        var places = new List<string> { Path.Combine(Home, FileName) };
        places.AddRange(Older().OrderByDescending(f => File.Exists(f) ? File.GetLastWriteTimeUtc(f) : DateTime.MinValue));
        foreach (var file in places.Where(File.Exists))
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
        if (ClipHistory.Span(data.ClipKeep) == null && data.ClipKeep != "never") data.ClipKeep = "day";
        return data;
    }

    public static void Write(string file, Data data)
    {
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(data, Options));
        File.Move(file + ".tmp", file, true);
    }

    public static bool Save(Data data)
    {
        try { Directory.CreateDirectory(Home); Write(Path.Combine(Home, FileName), data); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

public static class StartWithWindows
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "ABA Shortcut";

    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.DeleteValue("ABA ZOOM", false);   // the zoom is part of this app now
        if (on) key.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(Name, false);
    }

    public static bool IsSet()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(Name) != null;
    }
}
