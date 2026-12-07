using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ABAShortcut;

// The clipboard page of the window.
public partial class MainWindow
{
    bool clipReady;

    void InitClip()
    {
        if (clips == null) { NavClip.Visibility = Visibility.Collapsed; return; }
        ClipOn.IsChecked = data.ClipEnabled;
        foreach (var chip in new[] { KeepHour, KeepDay, KeepWeek, KeepMonth, KeepNever }) chip.IsChecked = (string)chip.Tag == data.ClipKeep;
        clips.Changed += () => { if (ClipPage.Visibility == Visibility.Visible) RefreshClip(); };
        clipReady = true;
    }

    public void ShowClipboard() => NavClip.IsChecked = true;

    void ClipSettingChanged(object sender, RoutedEventArgs e)
    {
        if (clips == null || !clipReady) return;
        try { ClipChanged(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { CrashLog.Write(ex); }
    }

    void ClipChanged()
    {
        data.ClipEnabled = ClipOn.IsChecked == true;
        foreach (var chip in new[] { KeepHour, KeepDay, KeepWeek, KeepMonth, KeepNever }) if (chip.IsChecked == true) data.ClipKeep = (string)chip.Tag;
        Persist();
        clips.Apply();
        RefreshClip();
    }

    void ClipClear(object sender, RoutedEventArgs e)
    {
        if (clips == null || clips.History.Items.Count == 0) return;
        if (MessageBox.Show(this, Lang.T("clip.clear.ask"), "ABA Shortcut", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        clips.Clear();
    }

    void RefreshClip()
    {
        if (clips == null || !clipReady) return;
        try { RefreshClipCore(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { CrashLog.Write(ex); }
    }

    void RefreshClipCore()
    {
        ClipNote.Text = data.ClipEnabled ? "" : Lang.T("clip.paused");
        ClipRows.Children.Clear();
        foreach (var item in clips.History.Items.Take(100)) ClipRows.Children.Add(ClipRow(item));
        ClipEmpty.Text = clips.History.Items.Count == 0 ? Lang.T("clip.empty") : "";
    }

    Border ClipRow(ClipItem item)
    {
        var dock = new DockPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var copy = new Button { Content = Lang.T("clip.copy"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 5, 10, 5) };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(item.Text); ClipNote.Text = Lang.T("clip.copied"); }
            catch (System.Runtime.InteropServices.ExternalException) { }
        };
        var delete = new Button { Content = Lang.T("delete"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 5, 10, 5) };
        delete.Click += (_, _) => clips!.Remove(item);
        actions.Children.Add(copy); actions.Children.Add(delete);
        DockPanel.SetDock(actions, Dock.Right); dock.Children.Add(actions);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0) };
        words.Children.Add(new TextBlock { Text = item.Text.Replace("\r", "").Replace('\n', ' ').Trim(), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
        words.Children.Add(new TextBlock { Text = item.When.ToString("g"), Style = (Style)FindResource("Hint"), FontSize = 11, Margin = new Thickness(0, 2, 0, 0) });
        dock.Children.Add(words);
        return new Border { Child = dock, Padding = new Thickness(8), Background = Brushes.White, BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 6), ToolTip = item.Text.Length > 600 ? item.Text[..600] + "…" : item.Text };
    }
}
