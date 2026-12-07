using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ABAShortcut;

/// <summary>Run with --selftest FOLDER. Used by the build to test the app and take screenshots.</summary>
static class SelfTest
{
    public static async Task<int> RunAsync(string dir)
    {
        var work = Path.Combine(dir, "work");
        var shots = Path.Combine(dir, "screenshots");
        Directory.CreateDirectory(work); Directory.CreateDirectory(shots);
        Environment.SetEnvironmentVariable("ABA_DATA_DIR", work);
        var log = new StringBuilder();
        int failures = 0;
        async Task Test(string name, Func<Task> body)
        {
            try { await body(); log.AppendLine("PASS " + name); }
            catch (Exception e) { failures++; log.AppendLine($"FAIL {name}: {e}"); }
        }
        static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
        const string signature = "Best regards,\nأحمد";
        static Data Sample() => new()
        {
            Shortcuts =
            {
                new Shortcut { Key = "hello", Text = "Hello" },
                new Shortcut { Key = "sig", Text = signature },
                new Shortcut { Key = "cur", Text = "A{cursor}B" },
                new Shortcut { Key = "fmt", Text = "Bold plain", Format = new() { new Para { Pieces = { new Piece { T = "Bold", B = true }, new Piece { T = " plain" } } } } },
                new Shortcut { Key = "thanks", Text = "Thank you for your email. I will get back to you shortly." }
            }
        };
        Lang.Use("en");

        await Test("replaces a shortcut when Space is pressed after it", () =>
        {
            var data = Sample();
            data.Shortcuts.Add(new Shortcut { Key = "pf", Text = "Please find" });
            data.Shortcuts.Add(new Shortcut { Key = "pfa", Text = "Please find attached" });
            data.Shortcuts.Add(new Shortcut { Key = "pfr", Text = "Please find the report" });
            var m = new Matcher(() => data);
            foreach (var c in "hi //hell") Check(m.Type(c.ToString()) == null, "fired early");
            Check(m.Type("O") == null, "fired without Space");
            var hit = m.Type(" ");
            Check(hit != null && hit.Shortcut.Text == "Hello" && hit.Erase == 7 && hit.Typed == "//hellO", "no hit");
            foreach (var c in "//pfa") m.Type(c.ToString());
            Check(m.Type(" ")?.Shortcut.Key == "pfa", "//pfa");
            foreach (var c in "//pfr") m.Type(c.ToString());
            Check(m.Type(" ")?.Shortcut.Key == "pfr", "//pfr");
            foreach (var c in "//pf") m.Type(c.ToString());
            Check(m.Type(" ")?.Shortcut.Key == "pf", "//pf");
            foreach (var c in "//pfx") m.Type(c.ToString());
            Check(m.Type(" ") == null, "an unknown ending fired");
            foreach (var c in "//sx") m.Type(c.ToString());
            m.Backspace(); m.Type("i"); m.Type("g");
            Check(m.Type(" ")?.Shortcut.Key == "sig", "correction with Backspace");
            foreach (var c in "//si") m.Type(c.ToString());
            m.Reset(); m.Type("g");
            Check(m.Type(" ") == null, "fired after reset");
            data.Prefix = ";;";
            foreach (var c in "//hello") m.Type(c.ToString());
            Check(m.Type(" ") == null, "old sign still works");
            foreach (var c in ";;hello") m.Type(c.ToString());
            Check(m.Type(" ") != null, "new sign");
            return Task.CompletedTask;
        });

        await Test("refuses shortcuts and signs that would clash", () =>
        {
            var have = Sample().Shortcuts;
            Check(Rules.Problem("//", "new", "x", have) == null, "good one refused");
            Check(Rules.Problem("//", "hell", "x", have) == null && Rules.Problem("//", "hello2", "x", have) == null, "a key that starts like another was refused");
            foreach (var bad in new[] { "", "has space", "HELLO" })
                Check(Rules.Problem("//", bad, "x", have) != null, "accepted " + bad);
            Check(Rules.Problem("//", "ok", " ", have) != null, "empty text accepted");
            Check(Rules.PrefixProblem(";;", have) == null, "good sign refused");
            Check(Rules.PrefixProblem("", have) != null && Rules.PrefixProblem("a b", have) != null, "bad sign accepted");
            return Task.CompletedTask;
        });

        await Test("date, time, clipboard and cursor are filled in", () =>
        {
            var ready = Rules.Prepare(new Shortcut { Text = "{date} at {time}: {cursor}[{clipboard}]" }, new DateTime(2026, 12, 5, 23, 18, 0), "abc");
            Check(ready.Plain == "5 December 2026 at 23:18: [abc]" && ready.Back == 5, $"{ready.Plain} / {ready.Back}");
            return Task.CompletedTask;
        });

        await Test("formatting survives the editor and reaches email as HTML and RTF", () =>
        {
            var paragraphs = new List<Para>
            {
                new() { Pieces = { new Piece { T = "Bold", B = true }, new Piece { T = " red", Color = "#DC2626", Size = 14 }, new Piece { T = " site", Link = "https://example.com/" } } },
                new() { List = "bullet", Pieces = { new Piece { T = "one", I = true } } },
                new() { List = "bullet", Pieces = { new Piece { T = "two", U = true } } },
                new() { Rtl = true, Pieces = { new Piece { T = "أحمد" } } }
            };
            var back = Rich.FromDocument(Rich.ToDocument(paragraphs));
            Check(back.Count == 4 && back[0].Pieces[0].B && !back[0].Pieces[1].B, "bold");
            Check(back[0].Pieces[1].Color == "#DC2626" && back[0].Pieces[1].Size == 14, "colour or size");
            Check(back[0].Pieces[2].Link == "https://example.com/" && !back[0].Pieces[2].U, "link");
            Check(back[1].List == "bullet" && back[1].Pieces[0].I && back[2].Pieces[0].U && back[3].Rtl, "list, underline or direction");
            Check(!Rich.HasFormatting(Rich.FromDocument(Rich.ToDocument(Rich.FromPlain(signature)))), "plain text counted as formatted");
            var html = Rich.Html(back);
            Check(html.Contains("<b>") && html.Contains("<ul>") && html.Contains("href=\"https://example.com/\"") && html.Contains("dir=\"rtl\""), html);
            var clip = Rich.ClipboardHtml(html);
            var bytes = Encoding.UTF8.GetBytes(clip);
            int At(string name) => int.Parse(clip.Substring(clip.IndexOf(name + ":") + name.Length + 1, 10));
            Check(Encoding.UTF8.GetString(bytes, At("StartFragment"), At("EndFragment") - At("StartFragment")) == html, "clipboard positions");
            var document = new System.Windows.Documents.FlowDocument();
            var range = new System.Windows.Documents.TextRange(document.ContentStart, document.ContentEnd);
            using (var rtf = new MemoryStream(Encoding.ASCII.GetBytes(Rich.Rtf(back)))) range.Load(rtf, DataFormats.Rtf);
            Check(range.Text.Contains("Bold red") && range.Text.Contains("أحمد"), "RTF: " + range.Text);
            return Task.CompletedTask;
        });

        await Test("shortcuts are saved, backed up and imported", () =>
        {
            Check(Store.Load().Shortcuts.Single().Key == "hello", "first run example");
            var save = Sample(); save.Prefix = ";;"; save.Language = "ar"; save.Undo = true; save.Excluded = "notepad";
            Check(Store.Save(save), "not saved");
            var loaded = Store.Load();
            Check(loaded.Prefix == ";;" && loaded.Language == "ar" && loaded.Undo && loaded.Excluded == "notepad", "settings lost");
            Check(loaded.Shortcuts.Single(s => s.Key == "sig").Text == signature, "Arabic or new line lost");
            Check(loaded.Shortcuts.Single(s => s.Key == "fmt").Format![0].Pieces[0].B, "formatting lost");
            var into = new Data { Shortcuts = { new Shortcut { Key = "hello", Text = "Mine" } } };
            var (added, skipped) = MainWindow.Merge(into, Sample());
            Check(added == 4 && skipped == 1 && into.Shortcuts[0].Text == "Mine", $"import {added}/{skipped}");
            return Task.CompletedTask;
        });

        await Test("start with Windows", () =>
        {
            StartWithWindows.Set(true); Check(StartWithWindows.IsSet(), "not set");
            StartWithWindows.Set(false); Check(!StartWithWindows.IsSet(), "not removed");
            return Task.CompletedTask;
        });

        await Test("typing in a real text box", async () =>
        {
            var data = Sample();
            using var expander = new Expander(data) { IncludeOwnWindows = true };
            Check(expander.Working, "keyboard hook did not start");
            var box = new TextBox { AcceptsReturn = true, FontSize = 18 };
            var window = Open(box);
            await Task.Delay(800);
            async Task Expect(string typed, string result)
            {
                box.Clear(); await Key(0x1B);
                await Keys(typed);
                for (int i = 0; i < 60 && box.Text.Replace("\r\n", "\n") != result; i++) await Task.Delay(50);
                await Task.Delay(100);
                var got = box.Text.Replace("\r\n", "\n");
                Check(got == result, $"typed '{typed.Replace("\b", "<back>")}', got '{got}'");
            }

            await Expect("ab //hello ", "ab Hello");
            await Expect("//helx\blo ", "Hello");
            await Expect("//sig ", signature);
            await Expect("//hello  there", "Hello there");
            await Expect("//hello", "//hello");
            await Expect("//cur x", "AxB");
            await Expect("//hello \b", "Hell");
            data.Undo = true;
            await Expect("//hello \b", "//hello");
            data.Undo = false;
            data.Prefix = ";;";
            await Expect(";;hello ", "Hello");
            data.Prefix = "//";
            data.Enabled = false;
            await Expect("//hello ", "//hello ");
            data.Enabled = true;
            using (var self = Process.GetCurrentProcess()) data.Excluded = "other, " + self.ProcessName;
            await Expect("//hello ", "//hello ");
            data.Excluded = "";
            expander.IncludeOwnWindows = false;
            await Expect("//hello ", "//hello ");
            window.Close();
        });

        await Test("formatted text is pasted and the clipboard is given back", async () =>
        {
            using var expander = new Expander(Sample()) { IncludeOwnWindows = true };
            var box = new RichTextBox { FontSize = 18 };
            var window = Open(box);
            Clipboard.SetText("keep me");
            await Task.Delay(800);
            await Key(0x1B);
            await Keys("//fmt ");
            string Text() => new System.Windows.Documents.TextRange(box.Document.ContentStart, box.Document.ContentEnd).Text.Trim();
            for (int i = 0; i < 60 && Text() != "Bold plain"; i++) await Task.Delay(50);
            Check(Text() == "Bold plain", $"got '{Text()}'");
            var pieces = Rich.FromDocument(box.Document).SelectMany(p => p.Pieces).ToList();
            Check(pieces.Any(p => p.B && p.T.Contains("Bold")) && pieces.Any(p => !p.B && p.T.Contains("plain")), "formatting not pasted");
            await Task.Delay(1500);
            Check(Clipboard.GetText() == "keep me", $"clipboard is '{Clipboard.GetText()}'");
            window.Close();
        });

        await Test("update version compare", () =>
        {
            Check(Updates.Evaluate("v1.0.1", new Version(1, 0, 0)).Available, "newer not detected");
            Check(!Updates.Evaluate("v1.0.0", new Version(1, 0, 0)).Available, "same version flagged");
            return Task.CompletedTask;
        });

        await Test("reads a GitHub release", () =>
        {
            var json = "{\"tag_name\":\"v9.0.0\",\"assets\":[{\"name\":\"ABAShortcut.exe\",\"browser_download_url\":\"https://example.invalid/a.exe\"}]}";
            Check(Updates.FromRelease(json, Updates.Current).Available, "not detected");
            return Task.CompletedTask;
        });

        await Test("update replaces the old exe", async () =>
        {
            var target = Path.Combine(work, "old app.exe");
            File.WriteAllText(target, "old");
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            foreach (var a in new[] { "--apply-update", target, "0" }) start.ArgumentList.Add(a);
            start.Environment["ABA_NO_RESTART"] = "1";
            using var p = Process.Start(start)!;
            await p.WaitForExitAsync(new CancellationTokenSource(60000).Token);
            Check(p.ExitCode == 0 && new FileInfo(target).Length == new FileInfo(Environment.ProcessPath!).Length, "not replaced");
        });

        await Test("screenshots", async () =>
        {
            var data = Sample();
            using var zoomer = new Zoomer(new Config());
            using var clips = new ClipService(data);
            clips.History.Items.Clear();
            clips.History.Add("Thanks for your email. I will reply by Thursday.", DateTime.Now.AddMinutes(-3));
            clips.History.Add("https://github.com/AbdulrahmanApps", DateTime.Now.AddMinutes(-40));
            clips.History.Add("مرحباً، شكراً لتواصلك معنا. سنرد عليك قريباً.", DateTime.Now.AddHours(-5));
            var window = new MainWindow(data, zoomer, clips) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
            window.Show();
            async Task Shot(string name)
            {
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                await Task.Delay(400);
                var root = window.Root;
                var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                // Drawn through a brush so that the right-to-left window is not saved mirrored.
                var drawing = new DrawingVisual();
                using (var dc = drawing.RenderOpen())
                {
                    if (window.FlowDirection == FlowDirection.RightToLeft) dc.PushTransform(new MatrixTransform(-1, 0, 0, 1, root.ActualWidth, 0));
                    dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                }
                bmp.Render(drawing);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
                using var fs = File.Create(Path.Combine(shots, name + ".png")); enc.Save(fs);
            }
            await Shot("1-shortcuts");
            window.Edit(data.Shortcuts.Single(s => s.Key == "fmt"));
            Check(window.Save(), "editing and saving failed");
            Check(data.Shortcuts.Single(s => s.Key == "fmt").Format != null, "formatting lost on save");
            window.Edit(data.Shortcuts.Single(s => s.Key == "fmt"));
            await Shot("2-edit");
            window.ShowZoom();
            await Shot("6-zoom");
            window.ShowClipboard();
            await Shot("8-clipboard");
            window.ShowSettings();
            Check(Credit.IsOn(window.SettingsStack), "credit missing");
            window.SetPrefix(";;"); Check(data.Prefix == ";;", "sign not changed");
            window.SetPrefix("//");
            await Shot("3-settings");
            data.Language = "ar"; window.Translate();
            await Shot("4-settings-arabic");
            window.ShowShortcuts();
            await Shot("5-shortcuts-arabic");
            Check(window.FontFamily.Source.Contains("Tajawal"), "Arabic does not use Tajawal: " + window.FontFamily.Source);
            window.ShowZoom();
            await Shot("7-zoom-arabic");
            window.ShowClipboard();
            await Shot("9-clipboard-arabic");
            data.Language = "en"; window.Translate();
            Check(window.FontFamily.Source == "Segoe UI", "English font changed");
            window.Hide();
        });

        await Test("zoom settings are saved with the shortcuts", () =>
        {
            new Config { Zoom = 4, Size = 400, Circle = false, Mode = "toggle", Kind = "key", Vk = 0x71 }.Save();
            var c = Config.Load();
            Check(c.Zoom == 4 && c.Size == 400 && !c.Circle && !c.Hold && c.TriggerName == "F2", c.TriggerName);
            File.WriteAllText(Path.Combine(work, "abazoom.json"), "{\"zoom\":99,\"size\":5,\"button\":9}");
            c = Config.Load();
            Check(c.Zoom == 2.5 && c.Size == 200 && c.Button == 2, "bad values not repaired");
            return Task.CompletedTask;
        });

        await Test("zoom: hold, toggle, escape and rebinding", () =>
        {
            var c = new Config(); bool visible = false; var seen = new List<ZoomAction>();
            var t = new TriggerLogic(() => c, () => visible, seen.Add);
            Check(t.Handle(true, 2, true, false) && t.Handle(true, 2, false, false), "middle button not taken");
            Check(seen.SequenceEqual([ZoomAction.Show, ZoomAction.Hide]), "hold");
            Check(!t.Handle(true, 0, true, false) && !t.Handle(false, 0x1B, true, false), "other input taken");
            seen.Clear(); c.Mode = "toggle"; t.Handle(true, 2, true, false); t.Handle(true, 2, false, false);
            Check(seen.SequenceEqual([ZoomAction.Toggle]), "toggle");
            seen.Clear(); visible = true; Check(t.Handle(false, 0x1B, true, false) && t.Handle(false, 0x1B, false, false), "escape");
            Check(seen.SequenceEqual([ZoomAction.Hide]), "escape hides");
            t.Recording = true; Check(!t.Handle(true, 0, true, true), "cancel button blocked");
            t.Handle(false, 0x20, true, false); t.Handle(false, 0x20, false, false);
            Check(c.Kind == "key" && c.Vk == 0x20 && !t.Recording && c.TriggerName == "Space", "rebind");
            return Task.CompletedTask;
        });

        await Test("zoom: real middle button and Esc drive the zoom window", async () =>
        {
            using var zoomer = new Zoomer(new Config());
            Check(zoomer.Working, "magnifier did not start");
            ZNative.SetCursorPos(500, 400);
            async Task Wait(bool visible, string what)
            {
                for (int i = 0; i < 100 && zoomer.Showing != visible; i++) await Task.Delay(30);
                Check(zoomer.Showing == visible, what);
            }
            // The very first click after the hooks start can be missed on a busy machine, so it is tried up to three times.
            for (int attempt = 0; attempt < 3 && !zoomer.Showing; attempt++)
            {
                ZNative.mouse_event(0x20, 0, 0, 0, IntPtr.Zero);
                for (int i = 0; i < 60 && !zoomer.Showing; i++) await Task.Delay(30);
                if (!zoomer.Showing) ZNative.mouse_event(0x40, 0, 0, 0, IntPtr.Zero);
            }
            await Wait(true, "did not open");
            await Task.Delay(300);
            ZNative.mouse_event(0x40, 0, 0, 0, IntPtr.Zero); await Wait(false, "did not close on release");
            zoomer.Config.Mode = "toggle";
            ZNative.mouse_event(0x20, 0, 0, 0, IntPtr.Zero); ZNative.mouse_event(0x40, 0, 0, 0, IntPtr.Zero); await Wait(true, "toggle did not open");
            ZNative.keybd_event(0x1B, 0, 0, IntPtr.Zero); ZNative.keybd_event(0x1B, 0, 2, IntPtr.Zero); await Wait(false, "Esc did not close");
        });

        await Test("zoom: every window size, shape and zoom level opens", async () =>
        {
            using var zoomer = new Zoomer(new Config { Mode = "toggle" });
            foreach (var shape in new[] { false, true })
                for (int size = 200; size <= 640; size += 40)
                {
                    zoomer.Config.Circle = shape; zoomer.Config.Size = size; zoomer.Config.Zoom = size % 80 == 0 ? 1.5 : 8;
                    zoomer.Changed(); zoomer.Open();
                    await Task.Delay(40);
                    Check(zoomer.Showing, $"did not open at {size}");
                }
        });

        await Test("zoom: scroll wheel changes the zoom while it is open", async () =>
        {
            using var zoomer = new Zoomer(new Config { Mode = "toggle" });
            ZNative.SetCursorPos(900, 500);
            Check(!zoomer.Logic.Scroll(120, false), "wheel taken while closed");
            zoomer.Open();
            // Like the button test, a wheel turn right after the hooks start can be missed, so it is tried up to three times.
            async Task Turn(int delta, double from, double to)
            {
                for (int attempt = 0; attempt < 3 && zoomer.Config.Zoom == from; attempt++)
                {
                    ZNative.mouse_event(0x800, 0, 0, delta, IntPtr.Zero);
                    for (int i = 0; i < 60 && zoomer.Config.Zoom == from; i++) await Task.Delay(30);
                }
                Check(zoomer.Config.Zoom == to, $"zoom {zoomer.Config.Zoom}");
            }
            await Turn(120, 2.5, 3);
            await Turn(-120, 3, 2.5);
        });

        await Test("clipboard history keeps, dedupes, limits and expires", () =>
        {
            var h = new ClipHistory(); var now = new DateTime(2026, 12, 7, 12, 0, 0);
            Check(h.Add("one", now.AddHours(-30)) && h.Add("two", now.AddMinutes(-90)) && h.Add("three", now), "not added");
            Check(!h.Add("   ", now) && !h.Add("", now) && !h.Add(new string('x', ClipHistory.MaxChars + 1), now), "bad text accepted");
            h.Add("one", now.AddMinutes(-1));
            Check(h.Items.Select(i => i.Text).SequenceEqual(["one", "three", "two"]), "copying again moves it to the top, once");
            for (int i = 0; i < 150; i++) h.Add("item " + i, now);
            Check(h.Items.Count == ClipHistory.Max && h.Items[0].Text == "item 149", "limit");
            var g = new ClipHistory(); g.Add("old", now.AddHours(-30)); g.Add("mid", now.AddMinutes(-90)); g.Add("new", now.AddMinutes(-5));
            Check(g.Purge("never", now) == 0 && g.Items.Count == 3, "never");
            Check(g.Purge("month", now) == 0, "month");
            Check(g.Purge("day", now) == 1 && g.Items.Count == 2, "day");
            Check(g.Purge("hour", now) == 1 && g.Items.Single().Text == "new", "hour");
            var file = Path.Combine(work, "clip-test.json");
            Check(g.Save(file) && ClipHistory.Load(file).Items.Single().Text == "new", "saved list");
            File.WriteAllText(file, "not json");
            Check(ClipHistory.Load(file).Items.Count == 0, "damaged file");
            return Task.CompletedTask;
        });

        await Test("clipboard history settings are saved", () =>
        {
            var d = Sample(); d.ClipEnabled = false; d.ClipKeep = "week";
            Check(Store.Save(d), "not saved");
            var back = Store.Load(); Check(!back.ClipEnabled && back.ClipKeep == "week", "settings lost");
            File.WriteAllText(Path.Combine(work, "abashortcut.json"), "{\"ClipKeep\":\"forever\",\"Shortcuts\":[{\"Key\":\"a\",\"Text\":\"b\"}]}");
            back = Store.Load(); Check(back.ClipKeep == "day" && back.ClipEnabled, "bad keep time not repaired");
            return Task.CompletedTask;
        });

        await Test("the real clipboard fills the history", async () =>
        {
            var d = Sample(); d.ClipEnabled = true; d.ClipKeep = "day";
            using var clips = new ClipService(d);
            clips.History.Items.Clear();
            Check(clips.Listening, "not listening");
            async Task Copy(string text)
            {
                for (int i = 0; i < 10; i++) { try { Clipboard.SetText(text); break; } catch (ExternalException) { await Task.Delay(50); } }
            }
            await Copy("first thing");
            for (int i = 0; i < 100 && clips.History.Items.Count == 0; i++) await Task.Delay(30);
            Check(clips.History.Items.FirstOrDefault()?.Text == "first thing", "copy not noticed");
            d.ClipEnabled = false; clips.Apply();
            Check(!clips.Listening, "still listening when off");
            await Copy("not recorded"); await Task.Delay(400);
            Check(clips.History.Items.All(i => i.Text != "not recorded"), "recorded while off");
            d.ClipEnabled = true; clips.Apply(); Check(clips.Listening, "did not start again");
        });

        await Test("zoom can be turned off", () =>
        {
            var c = new Config { Enabled = false }; var seen = new List<ZoomAction>();
            var t = new TriggerLogic(() => c, () => true, seen.Add);
            Check(!t.Handle(true, 2, true, false) && !t.Handle(true, 2, false, false) && !t.Scroll(120, false) && seen.Count == 0, "zoom reacted while off");
            c.Enabled = true; t.Handle(true, 2, true, false); t.Handle(true, 2, false, false);
            Check(seen.Count > 0, "zoom does not react when on");
            new Config { Enabled = false }.Save();
            Check(!Config.Load().Enabled, "off not saved");
            return Task.CompletedTask;
        });

        log.AppendLine(failures == 0 ? "ALL TESTS PASSED" : $"{failures} TEST(S) FAILED");
        File.WriteAllText(Path.Combine(dir, "selftest.log"), log.ToString());
        return failures == 0 ? 0 : 1;
    }

    static Window Open(Control box)
    {
        var window = new Window { Content = box, Width = 500, Height = 300, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        window.Show(); window.Activate();
        Native.SetForegroundWindow(new WindowInteropHelper(window).Handle);
        box.Focus();
        return window;
    }

    static async Task Key(int vk)
    {
        var inputs = new[] { Press(vk, 0), Press(vk, 2) };
        Native.SendInput(2, inputs, Marshal.SizeOf<Native.Input>());
        await Task.Delay(vk == 0x08 ? 150 : 40);
    }

    static async Task Keys(string text)
    {
        foreach (var c in text)
        {
            await Key(c switch { '/' => 0xBF, ';' => 0xBA, ' ' => 0x20, '\b' => 0x08, _ => char.ToUpperInvariant(c) });
            // Give a replacement time to happen before typing on, as a person would.
            await Task.Delay(20);
        }
    }

    static Native.Input Press(int vk, uint flags) => new()
    {
        Type = 1,
        U = new Native.InputUnion { Key = new Native.KeyInput { Vk = (ushort)vk, Flags = flags } }
    };
}
