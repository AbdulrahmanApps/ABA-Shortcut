using System.IO;
using System.Windows;
using Forms = System.Windows.Forms;

namespace ABAShortcut;

public partial class App : Application
{
    Mutex? single;
    EventWaitHandle? showSignal;
    Expander? expander;
    Zoomer? zoomer;
    ClipService? clips;
    Forms.NotifyIcon? tray;
    MainWindow? window;
    Data data = new();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 3 && e.Args[0] == "--apply-update")
        {
            Shutdown(await Updates.ApplyAsync(e.Args[1], int.TryParse(e.Args[2], out var pid) ? pid : 0));
            return;
        }
        if (e.Args.Length == 2 && e.Args[0] == "--updatecheck") { Shutdown(await Updates.LiveTestAsync(Path.GetFullPath(e.Args[1]))); return; }
        AppDomain.CurrentDomain.UnhandledException += (_, args) => CrashLog.Write(args.ExceptionObject as Exception);
        ZNative.MagInitialize();
        Preload.Run();
        if (e.Args.Length == 2 && e.Args[0] == "--selftest") { Shutdown(await SelfTest.RunAsync(Path.GetFullPath(e.Args[1]))); return; }

        single = new Mutex(true, @"Local\ABAShortcut", out var first);
        showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ABAShortcut.Show");
        if (!first && !TakeOverFromOldCopy(single)) { showSignal.Set(); Shutdown(); return; }

        DispatcherUnhandledException += (_, args) =>
        {
            CrashLog.Write(args.Exception);
            // Some errors carry no message, so the kind of error is always shown too.
            var text = string.IsNullOrWhiteSpace(args.Exception.Message) ? args.Exception.GetType().Name : $"{args.Exception.GetType().Name}: {args.Exception.Message}";
            var where = args.Exception.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("ABAShortcut"))?.Trim();
            if (where != null) text += "\n" + (where.Length > 160 ? where[..160] : where);
            MessageBox.Show(text + "\n\n" + Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABA Shortcut", "error.log"), "ABA Shortcut", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };
        data = Store.Load();
        Lang.Use(data.Language);
        expander = new Expander(data);
        if (!expander.Working)
        {
            MessageBox.Show("Windows did not allow ABA Shortcut to watch for shortcuts.", "ABA Shortcut", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1); return;
        }
        // The zoom is optional: if Windows will not start it, the shortcuts keep working.
        try
        {
            zoomer = new Zoomer(Config.Load());
            if (!zoomer.Working) { zoomer.Dispose(); zoomer = null; }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { CrashLog.Write(ex); zoomer = null; }
        try { clips = new ClipService(data); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { CrashLog.Write(ex); clips = null; }
        // Keep the startup entry pointing at this exe if it was moved.
        if (data.Startup) TrySetStartup();

        using (var icon = GetResourceStream(new Uri("pack://application:,,,/app.ico")).Stream)
            tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize), Text = "ABA Shortcut", Visible = true };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(Lang.T("tray.open"), null, (_, _) => OpenWindow());
        menu.Items.Add(Lang.T("tray.quit"), null, (_, _) => Shutdown());
        tray.ContextMenuStrip = menu;
        tray.MouseUp += (_, args) => { if (args.Button == Forms.MouseButtons.Left) OpenWindow(); };
        if (!data.Seen)
        {
            data.Seen = true; Store.Save(data);
            OpenWindow();
            tray.ShowBalloonTip(6000, "ABA Shortcut is by the clock", Lang.T("tray"), Forms.ToolTipIcon.Info);
        }
        MemoryTrim.Soon();
        var signal = showSignal;
        new Thread(() => { while (signal.WaitOne()) Dispatcher.BeginInvoke(OpenWindow); }) { IsBackground = true }.Start();
    }

    /// <summary>A copy that started before this exe file was saved is out of date, and when its exe was replaced while it ran it can fail
    /// in odd ways. It is closed so that the new exe simply takes over. Returns true when this copy now owns the app.</summary>
    static bool TakeOverFromOldCopy(Mutex single)
    {
        try
        {
            var exe = Environment.ProcessPath!;
            var saved = File.GetLastWriteTimeUtc(exe);
            bool closed = false;
            foreach (var other in System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
            {
                using (other)
                {
                    if (other.Id == Environment.ProcessId) continue;
                    try
                    {
                        if (other.StartTime.ToUniversalTime() >= saved) continue;
                        other.Kill();
                        other.WaitForExit(3000);
                        closed = true;
                    }
                    catch (Exception e) when (e is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception) { }
                }
            }
            if (!closed) return false;
            try { return single.WaitOne(3000); }
            catch (AbandonedMutexException) { return true; }   // the closed copy owned it; now this one does
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    static void TrySetStartup()
    {
        try { StartWithWindows.Set(true); }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
    }

    void OpenWindow()
    {
        window ??= new MainWindow(data, zoomer, clips);
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (tray != null) { tray.Visible = false; tray.Dispose(); }
        clips?.Dispose();
        zoomer?.Dispose();
        expander?.Dispose();
        ZNative.MagUninitialize();
        single?.Dispose();
        base.OnExit(e);
    }
}

/// <summary>Keeps a short note of unexpected errors. It never holds anything that was typed.</summary>
static class CrashLog
{
    public static void Write(Exception? error)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABA Shortcut");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "error.log");
            if (File.Exists(file) && new FileInfo(file).Length > 200_000) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:s} {Updates.Current} {error}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
