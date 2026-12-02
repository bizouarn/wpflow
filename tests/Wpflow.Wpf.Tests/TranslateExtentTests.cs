using System.Windows;
using System.Windows.Data;
using Wpflow.Core;
using Wpflow.Wpf;
using Rect = System.Windows.Rect;

namespace Wpflow.Wpf.Tests;

/// <summary>
///     A viewport brought back inside <see cref="FlowView.TranslateExtent" /> is the viewport: the refused request must not
///     come back when the limit is lifted or recomputed (as in Blazor, which stores the clamped value).
/// </summary>
public class TranslateExtentTests
{
    private static FlowView Limited()
    {
        var flow = CustomizationTests.Realize();
        flow.TranslateExtent = new Wpflow.Core.Rect(-100, -100, 1000, 800);
        flow.Viewport = new Viewport(5000, 3000, 1); // far outside the limit
        return flow;
    }

    [Fact]
    public void Lifting_the_limit_leaves_the_view_where_it_is()
    {
        Sta.Run(() =>
        {
            var flow = Limited();
            var shown = flow.Viewport;
            Assert.Equal(new Viewport(100, 100, 1), shown);

            flow.TranslateExtent = null;

            Assert.Equal(shown, flow.Viewport);
        });
    }

    [Fact]
    public void Widening_the_limit_leaves_the_view_where_it_is()
    {
        Sta.Run(() =>
        {
            var flow = Limited();
            var shown = flow.Viewport;

            flow.TranslateExtent = new Wpflow.Core.Rect(-9000, -9000, 20000, 20000);

            Assert.Equal(shown, flow.Viewport);
        });
    }

    [Fact]
    public void Narrowing_the_limit_brings_the_view_inside()
    {
        Sta.Run(() =>
        {
            var flow = Limited();

            flow.TranslateExtent = new Wpflow.Core.Rect(0, 0, 900, 700);

            Assert.Equal(new Viewport(0, 0, 1), flow.Viewport);
        });
    }

    [Fact]
    public void Resizing_the_view_does_not_bring_back_a_refused_position()
    {
        Sta.Run(() =>
        {
            var flow = Limited();
            flow.Viewport = new Viewport(-5000, 100, 1); // the right edge: where it is depends on the width
            Assert.Equal(new Viewport(-100, 100, 1), flow.Viewport);

            flow.Width = 600; // a narrower view may travel further inside the same limit
            flow.Measure(new Size(600, 600));
            flow.Arrange(new Rect(0, 0, 600, 600));
            flow.UpdateLayout();

            Assert.Equal(new Viewport(-100, 100, 1), flow.Viewport);
        });
    }

    private sealed class Holder : DependencyObject
    {
        public static readonly DependencyProperty ValueProperty =
            DependencyProperty.Register("Value", typeof(Viewport), typeof(Holder), new PropertyMetadata(Viewport.Identity));
    }

    [Fact]
    public void A_two_way_binding_survives_a_change_of_limit()
    {
        Sta.Run(() =>
        {
            var flow = CustomizationTests.Realize();
            var holder = new Holder();
            BindingOperations.SetBinding(flow, FlowView.ViewportProperty,
                new Binding { Source = holder, Path = new PropertyPath(Holder.ValueProperty), Mode = BindingMode.TwoWay });
            flow.TranslateExtent = new Wpflow.Core.Rect(-100, -100, 1000, 800);
            holder.SetValue(Holder.ValueProperty, new Viewport(5000, 3000, 1));

            flow.TranslateExtent = null;

            Assert.Equal(new Viewport(100, 100, 1), flow.Viewport);
            Assert.NotNull(BindingOperations.GetBindingExpression(flow, FlowView.ViewportProperty));
            holder.SetValue(Holder.ValueProperty, new Viewport(7, 8, 1));
            Assert.Equal(new Viewport(7, 8, 1), flow.Viewport);
        });
    }
}
