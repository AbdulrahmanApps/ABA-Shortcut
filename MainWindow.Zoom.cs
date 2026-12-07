using System.Windows;
using System.Windows.Controls;

namespace ABAShortcut;

// The zoom page of the window.
public partial class MainWindow
{
    bool zoomReady;

    void InitZoom()
    {
        if (zoomer == null) { ZoomControls.IsEnabled = ZoomOn.IsEnabled = false; ZoomFailed.Visibility = Visibility.Visible; return; }
        var c = zoomer.Config;
        ZoomOn.IsChecked = c.Enabled;
        HoldChip.IsChecked = c.Hold; ToggleChip.IsChecked = !c.Hold;
        CircleChip.IsChecked = c.Circle; SquareChip.IsChecked = !c.Circle;
        ZoomSlider.Value = c.Zoom; SizeSlider.Value = c.Size;
        SmoothOff.IsChecked = c.Smoothing == "off"; SmoothNormal.IsChecked = c.Smoothing == "normal"; SmoothStrong.IsChecked = c.Smoothing == "strong";
        Wheel.IsChecked = c.Wheel;
        zoomer.SettingsChanged += FromZoomer;
        zoomReady = true;
        RefreshZoom();
    }

    public void ShowZoom() => NavZoom.IsChecked = true;

    void FromZoomer()
    {
        // The scroll wheel may have changed the zoom.
        zoomReady = false;
        ZoomSlider.Value = zoomer!.Config.Zoom;
        zoomReady = true;
        RefreshZoom();
    }

    void RefreshZoom()
    {
        if (zoomer == null || !zoomReady) return;
        var c = zoomer.Config;
        TriggerText.Text = zoomer.Logic.Recording ? Lang.T("zoom.press") : c.TriggerName;
        ChangeButton.Content = Lang.T(zoomer.Logic.Recording ? "zoom.cancel" : "zoom.change");
        ModeHint.Text = Lang.T(c.Hold ? "zoom.hint.hold" : "zoom.hint.toggle");
        ZoomText.Text = $"{c.Zoom:0.0}×";
        SizeText.Text = $"{c.Size} px";
    }

    void ChangeTrigger(object sender, RoutedEventArgs e)
    {
        if (zoomer == null) return;
        zoomer.Logic.Recording = !zoomer.Logic.Recording;
        RefreshZoom();
    }

    void ZoomSettingChanged(object sender, RoutedEventArgs e)
    {
        if (zoomer == null) return;
        var c = zoomer.Config;
        var mode = HoldChip.IsChecked == true ? "hold" : "toggle";
        c.Enabled = ZoomOn.IsChecked == true;
        if (mode != c.Mode || !c.Enabled) zoomer.Close();
        c.Mode = mode;
        c.Circle = CircleChip.IsChecked == true;
        c.Smoothing = SmoothOff.IsChecked == true ? "off" : SmoothStrong.IsChecked == true ? "strong" : "normal";
        c.Wheel = Wheel.IsChecked == true;
        zoomer.Changed(); RefreshZoom();
    }

    void SliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (zoomer == null || !zoomReady) return;
        zoomer.Config.Zoom = ZoomSlider.Value;
        zoomer.Config.Size = (int)SizeSlider.Value;
        zoomer.Changed(); RefreshZoom();
    }
}
