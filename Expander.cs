using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace ABAShortcut;

/// <summary>Watches typing in other apps and replaces a shortcut with its text. Nothing typed is saved or sent anywhere.</summary>
sealed class Expander : IDisposable
{
    /// <summary>Marks the keys this app types itself, so they are not read again.</summary>
    static readonly IntPtr Mine = new(0x41424153);

    sealed record Done(IntPtr Window, string Typed, Ready Text);

    readonly Data data;
    readonly Matcher matcher;
    readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    readonly Native.HookProc keyboard, mouse;
    readonly IntPtr keyboardHook, mouseHook;
    IntPtr lastWindow;
    Done? last;
    IDataObject? saved;
    DispatcherTimer? restore;

    public bool Working => keyboardHook != IntPtr.Zero && mouseHook != IntPtr.Zero;
    /// <summary>Normally off, so that shortcuts can be written in this app. The tests turn it on.</summary>
    public bool IncludeOwnWindows { get; set; }

    public Expander(Data data)
    {
        this.data = data;
        matcher = new Matcher(() => data);
        keyboard = Keyboard; mouse = Mouse;
        var module = Native.GetModuleHandle(null);
        keyboardHook = Native.SetWindowsHookEx(13, keyboard, module, 0);
        mouseHook = Native.SetWindowsHookEx(14, mouse, module, 0);
    }

    static bool Held(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    void Forget() { matcher.Reset(); last = null; }

    IntPtr Keyboard(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code >= 0 && (int)wParam is 0x100 or 0x104)
            {
                var key = Marshal.PtrToStructure<Native.KeyData>(lParam);
                if (key.Extra != Mine && Pressed(key)) return 1;
            }
        }
        catch (Exception e) { CrashLog.Write(e); Forget(); }   // an error must never escape into Windows
        return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    IntPtr Mouse(int code, IntPtr wParam, IntPtr lParam)
    {
        // A click may move the cursor, so what was typed before no longer counts.
        if (code >= 0 && (int)wParam is 0x201 or 0x204 or 0x207 or 0x20B) Forget();
        return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    bool Excluded(uint process)
    {
        if (data.Excluded.Length == 0) return false;
        try
        {
            using var p = Process.GetProcessById((int)process);
            return data.Excluded.Split([',', '،', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(n => p.ProcessName.Equals(n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    /// <summary>Returns true when the key was used by this app and must not reach the other one.</summary>
    bool Pressed(Native.KeyData key)
    {
        int vk = key.Vk;
        // Shift, Ctrl, Alt, Windows and the lock keys type nothing by themselves.
        if (vk is 0x10 or 0x11 or 0x12 or 0x14 or 0x90 or 0x91 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5)) return false;
        var window = Native.GetForegroundWindow();
        if (window != lastWindow) { Forget(); lastWindow = window; }
        uint thread = Native.GetWindowThreadProcessId(window, out var process);
        if (!data.Enabled || (process == Environment.ProcessId && !IncludeOwnWindows)) { Forget(); return false; }

        bool control = Held(0x11), alt = Held(0x12), altGr = control && Held(0xA5);
        if (Held(0x5B) || Held(0x5C) || ((control || alt) && !altGr)) { Forget(); return false; }
        if (vk == 0x08)
        {
            if (last is { } done && done.Window == window && data.Undo && done.Text.Back == 0)
            {
                last = null;
                dispatcher.BeginInvoke(DispatcherPriority.Send, () => Undo(done));
                return true;
            }
            last = null;
            matcher.Backspace(); return false;
        }
        last = null;

        string typed;
        if (vk == 0xE7) typed = ((char)key.Scan).ToString();   // text sent by an on-screen keyboard or similar
        else
        {
            var state = new byte[256];
            if (Held(0x10)) state[0x10] = 0x80;
            state[0x14] = (byte)(Native.GetKeyState(0x14) & 1);
            if (altGr) state[0x11] = state[0x12] = 0x80;
            state[vk & 0xFF] = 0x80;
            var buffer = new StringBuilder(8);
            // Flag 4 reads the character without disturbing accents the person is in the middle of typing.
            int count = Native.ToUnicodeEx((uint)vk, (uint)key.Scan, state, buffer, 8, 4, Native.GetKeyboardLayout(thread));
            if (count < 0) return false;
            typed = count == 0 ? "" : buffer.ToString(0, Math.Min(count, buffer.Length));
        }
        // Enter, Tab, Esc, the arrows and other keys without a character start afresh.
        if (typed.Length == 0 || typed.Any(char.IsControl)) { matcher.Reset(); return false; }

        var hit = matcher.Type(typed);
        if (hit == null || Excluded(process)) return false;
        // Windows wants an answer from the hook at once, so the typing happens right after.
        dispatcher.BeginInvoke(DispatcherPriority.Send, () => Replace(window, hit));
        return true;
    }

    // ---------- inserting ----------

    sealed class Keys
    {
        readonly List<Native.Input> inputs = new();
        public void Add(int vk, int scan, uint flags) => inputs.Add(new Native.Input
        {
            Type = 1,
            U = new Native.InputUnion { Key = new Native.KeyInput { Vk = (ushort)vk, Scan = (ushort)scan, Flags = flags, Extra = Mine } }
        });
        // The arrow keys are "extended" keys; without that flag they can act as number pad keys.
        public void Tap(int vk) { uint extended = vk is >= 0x25 and <= 0x28 ? 1u : 0; Add(vk, 0, extended); Add(vk, 0, extended | 2); }
        public void With(int modifier, int vk) { Add(modifier, 0, 0); Tap(vk); Add(modifier, 0, 2); }
        public void Text(string text)
        {
            foreach (var c in text)
            {
                // Shift+Enter makes a new line without sending the message in chat apps.
                if (c == '\n') With(0x10, 0x0D);
                else if (c != '\r') { Add(0, c, 4); Add(0, c, 4 | 2); }   // typed as plain characters, in any language
            }
        }
        public void Send()
        {
            var all = inputs.ToArray();
            if (all.Length > 0 && Native.SendInput((uint)all.Length, all, Marshal.SizeOf<Native.Input>()) != all.Length)
                CrashLog.Write(new InvalidOperationException($"Windows refused the typing (error {Marshal.GetLastWin32Error()})."));
        }
    }

    void Replace(IntPtr window, Hit hit)
    {
        try
        {
            var text = Rules.Prepare(hit.Shortcut, DateTime.Now, ClipboardText());
            var keys = new Keys();
            for (int i = 0; i < hit.Erase; i++) keys.Tap(0x08);
            if (text.Format != null && Put(text))
            {
                // A held Shift would turn paste into "paste without formatting".
                foreach (var shift in new[] { 0xA0, 0xA1 }) if (Held(shift)) keys.Add(shift, 0, 2);
                keys.With(0x11, 0x56);
            }
            else keys.Text(text.Plain);
            int arrow = Rich.IsRtl(text.Plain) ? 0x27 : 0x25;
            if (text.Format == null) { for (int i = 0; i < text.Back; i++) keys.Tap(arrow); keys.Send(); }
            else
            {
                keys.Send();
                if (text.Back > 0)
                    Later(250, () => { var move = new Keys(); for (int i = 0; i < text.Back; i++) move.Tap(arrow); move.Send(); });
            }
            last = new Done(window, hit.Typed, text);
            if (data.Sound) System.Media.SystemSounds.Asterisk.Play();
        }
        catch (Exception e) { CrashLog.Write(e); }
    }

    void Undo(Done done)
    {
        try { UndoCore(done); }
        catch (Exception e) when (e is not OutOfMemoryException) { CrashLog.Write(e); }
    }

    void UndoCore(Done done)
    {
        var keys = new Keys();
        if (done.Text.Format != null) keys.With(0x11, 0x5A);   // Ctrl+Z takes back the paste
        else for (int i = 0; i < done.Text.Plain.Count(c => !char.IsLowSurrogate(c)); i++) keys.Tap(0x08);
        keys.Text(done.Typed);
        keys.Send();
    }

    static void Later(int milliseconds, Action action)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); action(); };
        timer.Start();
    }

    /// <summary>When this app last wrote to the clipboard itself, so the clipboard history can ignore it.</summary>
    internal static long LastClipboardWrite;

    static string ClipboardText()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
        catch (COMException) { return ""; }
    }

    /// <summary>Places formatted text on the clipboard for a moment, then gives the person's own content back.</summary>
    bool Put(Ready text)
    {
        try
        {
            if (saved == null) saved = Copy(Clipboard.GetDataObject());
            var content = new DataObject();
            content.SetData(DataFormats.UnicodeText, text.Plain.Replace("\n", "\r\n"));
            content.SetData(DataFormats.Rtf, Rich.Rtf(text.Format!));
            content.SetData(DataFormats.Html, Rich.ClipboardHtml(Rich.Html(text.Format!)));
            // Keeps this passing copy out of clipboard history.
            content.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]));
            LastClipboardWrite = Environment.TickCount64;
            Clipboard.SetDataObject(content, true);
            restore?.Stop();
            restore = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            restore.Tick += (_, _) => Restore();
            restore.Start();
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { CrashLog.Write(e); return false; }   // typed plainly instead
    }

    static IDataObject? Copy(IDataObject? source)
    {
        if (source == null) return null;
        var copy = new DataObject();
        bool any = false;
        foreach (var format in new[] { DataFormats.UnicodeText, DataFormats.Rtf, DataFormats.Html, DataFormats.FileDrop, DataFormats.Bitmap })
        {
            try
            {
                if (source.GetDataPresent(format, false) && source.GetData(format, false) is { } value) { copy.SetData(format, value); any = true; }
            }
            catch (Exception e) when (e is ExternalException or OutOfMemoryException) { }
        }
        return any ? copy : null;
    }

    void Restore()
    {
        restore?.Stop();
        try
        {
            LastClipboardWrite = Environment.TickCount64;
            if (saved != null) Clipboard.SetDataObject(saved, true);
            else Clipboard.Clear();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { CrashLog.Write(e); }
        saved = null;
    }

    public void Dispose()
    {
        if (restore?.IsEnabled == true) Restore();
        Native.UnhookWindowsHookEx(keyboardHook);
        Native.UnhookWindowsHookEx(mouseHook);
    }
}
