using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;

namespace Wpflow.Wpf.Tests;

public class FlowControlsTests
{
    private static FlowControls Controls(FlowView flow, Action<FlowControls>? configure = null)
    {
        var controls = new FlowControls { Style = (Style)Application.Current.TryFindResource(typeof(FlowControls)) };
        configure?.Invoke(controls);
        flow.Content = controls;
        controls.Flow = flow; // outside a window, Loaded is not raised: the view is given
        flow.UpdateLayout();
        controls.ApplyTemplate();
        return controls;
    }

    private static T Part<T>(FlowControls controls, string name) where T : FrameworkElement =>
        (T)controls.Template.FindName(name, controls);

    [Fact]
    public void Every_button_has_an_automation_id_and_a_name_from_its_label()
    {
        Sta.Run(() =>
        {
            var controls = Controls(CustomizationTests.Realize());

            foreach (var (part, id, name) in new[]
                     {
                         ("PART_ZoomIn", "ZoomIn", "Zoom in"), ("PART_ZoomOut", "ZoomOut", "Zoom out"),
                         ("PART_ZoomLevel", "ZoomLevel", "Zoom to 100%"), ("PART_Fit", "FitView", "Fit view"), ("PART_Lock", "Lock", "Lock")
                     })
            {
                var button = Part<ButtonBase>(controls, part);
                Assert.Equal(id, AutomationProperties.GetAutomationId(button));
                Assert.Equal(name, AutomationProperties.GetName(button));
                Assert.Equal(name, button.ToolTip);
            }
        });
    }

    [Fact]
    public void Labels_can_be_translated_and_the_lock_label_follows_the_state()
    {
        Sta.Run(() =>
        {
            var flow = CustomizationTests.Realize();
            var controls = Controls(flow, c =>
            {
                c.ZoomInLabel = "Hineinzoomen";
                c.LockLabel = "Sperren";
                c.UnlockLabel = "Freigeben";
            });
            var zoomIn = Part<Button>(controls, "PART_ZoomIn");
            var lockButton = Part<ToggleButton>(controls, "PART_Lock");

            Assert.Equal("Hineinzoomen", AutomationProperties.GetName(zoomIn));
            Assert.Equal("Sperren", AutomationProperties.GetName(lockButton));
            flow.IsLocked = true;
            Assert.Equal("Freigeben", AutomationProperties.GetName(lockButton));
            Assert.Equal("Freigeben", lockButton.ToolTip);
        });
    }

    [Fact]
    public void The_zoom_level_is_shown_on_demand_follows_the_view_and_goes_back_to_100()
    {
        Sta.Run(() =>
        {
            var flow = CustomizationTests.Realize();
            var clicks = 0;
            var controls = Controls(flow);
            controls.ZoomLevelClicked += (_, _) => clicks++;
            var level = Part<Button>(controls, "PART_ZoomLevel");

            Assert.Equal(Visibility.Collapsed, level.Visibility);
            controls.ShowZoomLevel = true;
            Assert.Equal(Visibility.Visible, level.Visibility);
            Assert.Equal("100%", controls.ZoomLevelText);

            flow.ZoomTo(1.5);
            Assert.Equal("150%", controls.ZoomLevelText);
            controls.Language = XmlLanguage.GetLanguage("de-DE");
            controls.ZoomLevelFormat = "{0:0.0} %";
            Assert.Equal((150.0).ToString("0.0", CultureInfo.GetCultureInfo("de-DE")) + " %", controls.ZoomLevelText);

            ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(level).GetPattern(PatternInterface.Invoke)!).Invoke();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            Assert.Equal(1, flow.Viewport.Zoom, 6);
            Assert.Equal(1, clicks);
        });
    }
}
