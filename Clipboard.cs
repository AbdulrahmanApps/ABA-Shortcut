using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ABAShortcut;

public class ClipItem
{
    public string Text { get; set; } = "";
    public DateTime When { get; set; }
}

/// <summary>The list of copied text. Newest first; the same text is only kept once.</summary>
public sealed class ClipHistory
{
    public const int Max = 100, MaxChars = 20000;
    public List<ClipItem> Items { get; } = new();

    public static TimeSpan? Span(string keep) => keep switch
    {
        "hour" => TimeSpan.FromHours(1), "day" => TimeSpan.FromDays(1), "week" => TimeSpan.FromDays(7), "month" => TimeSpan.FromDays(30), _ => null
    };

    public bool Add(string? text, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxChars) return false;
        Items.RemoveAll(i => i.Text == text);
        Items.Insert(0, new ClipItem { Text = text, When = now });
        if (Items.Count > Max) Items.RemoveRange(Max, Items.Count - Max);
        return true;
    }

    /// <summary>Removes what is older than the chosen time. Returns how many were removed.</summary>
    public int Purge(string keep, DateTime now) => Span(keep) is TimeSpan span ? Items.RemoveAll(i => now - i.When > span) : 0;

    public static ClipHistory Load(string file)
    {
        var history = new ClipHistory();
        try
        {
            if (File.Exists(file))
                foreach (var i in JsonSerializer.Deserialize<List<ClipItem>>(File.ReadAllText(file)) ?? new())
                    if (i?.Text != null && i.Text.Length <= MaxChars && history.Items.Count < Max) history.Items.Add(i);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return history;
    }

    public bool Save(string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(Items));
            File.Move(file + ".tmp", file, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>Watches the clipboard for copied text and keeps the history. Nothing leaves this PC.</summary>
public sealed class ClipService : IDisposable
{
    const int WmClipboardUpdate = 0x031D;
    [DllImport("user32.dll", SetLastError = true)] static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll", SetLastError = true)] static extern bool RemoveClipboardFormatListener(IntPtr window);

    readonly Data data;
    readonly DispatcherTimer purge = new() { Interval = TimeSpan.FromMinutes(1) };
    readonly DispatcherTimer save = new() { Interval = TimeSpan.FromSeconds(1) };
    HwndSource? source;
    public ClipHistory History { get; }
    public static string File_ => Path.Combine(Store.Home, "clipboard.json");
    public event Action? Changed;
    public bool Listening => source != null;

    public ClipService(Data data)
    {
        this.data = data;
        History = ClipHistory.Load(File_);
        History.Purge(data.ClipKeep, DateTime.Now);
        purge.Tick += (_, _) => Guard(() => { if (History.Purge(data.ClipKeep, DateTime.Now) > 0) { Flush(); Changed?.Invoke(); } });
        save.Tick += (_, _) => Guard(Flush);
        purge.Start();
        Apply();
    }

    /// <summary>Follows the settings: starts or stops listening, and removes what is too old.</summary>
    public void Apply()
    {
        if (data.ClipEnabled && source == null)
        {
            source = new HwndSource(0, 0, 0, 0, 0, "ABAClipboard", new IntPtr(-3));   // a hidden message-only window
            source.AddHook(Hook);
            if (!AddClipboardFormatListener(source.Handle)) { source.Dispose(); source = null; }
        }
        else if (!data.ClipEnabled && source != null) Stop();
        if (History.Purge(data.ClipKeep, DateTime.Now) > 0) { SaveSoon(); Changed?.Invoke(); }
    }

    void Stop()
    {
        if (source == null) return;
        RemoveClipboardFormatListener(source.Handle);
        source.RemoveHook(Hook);
        source.Dispose();
        source = null;
    }

    IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmClipboardUpdate) { handled = true; _ = Read(); }
        return IntPtr.Zero;
    }

    async Task Read()
    {
        try
        {
            if (Environment.TickCount64 - Expander.LastClipboardWrite < 1500) return;   // this app's own paste
            for (int tries = 0; tries < 6; tries++)
            {
                try
                {
                    // Password managers mark what they copy so that history tools skip it.
                    if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") || !Clipboard.ContainsText()) return;
                    if (History.Add(Clipboard.GetText(), DateTime.Now)) { SaveSoon(); Changed?.Invoke(); }
                    return;
                }
                catch (ExternalException) { await Task.Delay(60); }   // another app is using the clipboard
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { CrashLog.Write(e); }
    }

    static void Guard(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is not OutOfMemoryException) { CrashLog.Write(e); }
    }

    void SaveSoon() { save.Stop(); save.Start(); }

    public void Flush() { save.Stop(); Guard(() => History.Save(File_)); }

    public void Remove(ClipItem item) { History.Items.Remove(item); Flush(); Changed?.Invoke(); }
    public void Clear() { History.Items.Clear(); Flush(); Changed?.Invoke(); }

    public void Dispose()
    {
        purge.Stop();
        if (save.IsEnabled) Flush();
        Stop();
    }
}
