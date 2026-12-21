using System.Collections.ObjectModel;
using System.Windows;
using Wpflow.Core;

namespace Wpflow.Wpf.Tests;

/// <summary>
///     With NodesSource or EdgesSource, the settings that write into the ViewModels by themselves (history, keyboard deletion,
///     cut and paste) are off unless the application sets them.
/// </summary>
public class MvvmDefaultsTests
{
    private sealed record Vm(string Id, double X, double Y);

    private static ObservableCollection<Vm> Source() => [new("a", 0, 0)];

    private static void AssertOff(FlowView flow)
    {
        Assert.False(flow.HistoryEnabled);
        Assert.False(flow.DeleteKeyEnabled);
        Assert.False(flow.ClipboardShortcutsEnabled);
    }

    private static void AssertOn(FlowView flow)
    {
        Assert.True(flow.HistoryEnabled);
        Assert.True(flow.DeleteKeyEnabled);
        Assert.True(flow.ClipboardShortcutsEnabled);
    }

    [Fact]
    public void Without_a_source_the_settings_keep_their_defaults()
    {
        Sta.Run(() => AssertOn(new FlowView()));
    }

    [Fact]
    public void A_nodes_or_edges_source_turns_them_off_and_removing_it_turns_them_on_again()
    {
        Sta.Run(() =>
        {
            var flow = new FlowView { NodesSource = Source() };
            AssertOff(flow);
            flow.NodesSource = null;
            AssertOn(flow);

            flow.EdgesSource = new ObservableCollection<object>();
            AssertOff(flow);
            flow.ClearValue(FlowView.EdgesSourceProperty);
            AssertOn(flow);
        });
    }

    [Fact]
    public void A_value_set_before_or_after_the_source_wins()
    {
        Sta.Run(() =>
        {
            var before = new FlowView { HistoryEnabled = true, DeleteKeyEnabled = true, ClipboardShortcutsEnabled = true };
            before.NodesSource = Source();
            Assert.True(before.HistoryEnabled);
            Assert.True(before.DeleteKeyEnabled);
            Assert.True(before.ClipboardShortcutsEnabled);

            var after = new FlowView { NodesSource = Source() };
            after.HistoryEnabled = true;
            after.DeleteKeyEnabled = true;
            after.ClipboardShortcutsEnabled = true;
            AssertOn(after);

            // Cleared, then bound to another source: back to the default of a bound view.
            after.ClearValue(FlowView.HistoryEnabledProperty);
            after.ClearValue(FlowView.DeleteKeyEnabledProperty);
            after.ClearValue(FlowView.ClipboardShortcutsEnabledProperty);
            after.NodesSource = Source();
            AssertOff(after);
        });
    }

    [Fact]
    public void A_value_from_a_style_or_a_binding_counts_as_set()
    {
        Sta.Run(() =>
        {
            var style = new Style(typeof(FlowView));
            style.Setters.Add(new Setter(FlowView.HistoryEnabledProperty, true));
            var styled = new FlowView { Style = style, NodesSource = Source() };
            Assert.True(styled.HistoryEnabled);

            var bound = new FlowView { DataContext = new { Undo = true }, NodesSource = Source() };
            bound.SetBinding(FlowView.HistoryEnabledProperty, "Undo");
            Assert.True(bound.HistoryEnabled);
        });
    }

    [Fact]
    public void A_bound_view_records_no_history_unless_asked()
    {
        Sta.Run(() =>
        {
            var vms = Source();
            var flow = new FlowView { NodesSource = vms };
            flow.ApplyNodeChanges([new NodeRemoveChange("a")]);
            Assert.False(flow.CanUndo);

            var asked = new FlowView { NodesSource = Source(), HistoryEnabled = true };
            asked.PushHistory();
            asked.ApplyNodeChanges([new NodeRemoveChange("a")]);
            Assert.True(asked.CanUndo);
        });
    }
}
