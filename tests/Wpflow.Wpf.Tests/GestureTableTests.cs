using System.Windows.Markup;
using Wpflow.Core;

namespace Wpflow.Wpf.Tests;

/// <summary><see cref="FlowView.Gestures" />: the table of the gestures, also written as text in XAML.</summary>
public class GestureTableTests
{
    [Fact]
    public void The_gesture_table_is_written_as_text_in_XAML() => Sta.Run(() =>
    {
        Assert.Equal(FlowGestureMap.Default, new FlowView().Gestures);

        var flow = (FlowView)XamlReader.Parse(
            "<FlowView xmlns='clr-namespace:Wpflow.Wpf;assembly=Wpflow.Wpf' Gestures='SplitEdge=DoubleClick; CutEdges=Ctrl+Alt+Click' />");

        Assert.Equal(FlowGesture.DoubleClick, flow.Gestures!.SplitEdge);
        Assert.Equal(new FlowGesture(FlowModifiers.Control | FlowModifiers.Alt), flow.Gestures.CutEdges);
        Assert.Equal(FlowGestureMap.Default.DisconnectHandle, flow.Gestures.DisconnectHandle);
    });
}
