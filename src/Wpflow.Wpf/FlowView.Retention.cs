using System.Windows;
using Wpflow.Core;

namespace Wpflow.Wpf;

/// <summary>
///     With virtualization, the elements of the nodes that leave the keep zone are not thrown away at once: they stay in the
///     canvas, collapsed, in a bounded <see cref="RetentionPool{T}" />. They are no longer kept up to date there; the node is
///     applied again when it comes back. Creating them again is what a zoom in and out would otherwise spend its frames on.
///     The size of the pool is <see cref="RetentionLimit" />.
/// </summary>
public partial class FlowView
{
    private const int DefaultRetentionLimit = 1000;

    /// <summary>
    ///     With <see cref="OnlyRenderVisibleElements" />, how many elements that went beyond the keep zone are held, hidden,
    ///     for their return: this many nodes, and as many edges. 0 holds none: they are removed at once. 1000 by default.
    /// </summary>
    public static readonly DependencyProperty RetentionLimitProperty = DependencyProperty.Register(
        nameof(RetentionLimit), typeof(int), typeof(FlowView),
        new PropertyMetadata(DefaultRetentionLimit, (d, _) => ((FlowView)d).ApplyRetentionLimit()));

    public int RetentionLimit
    {
        get => (int)GetValue(RetentionLimitProperty);
        set => SetValue(RetentionLimitProperty, value);
    }

    private readonly RetentionPool<NodeHost> _retainedHosts = new(DefaultRetentionLimit);

    private void ApplyRetentionLimit()
    {
        _retainedHosts.Capacity = RetentionLimit;
        while (_retainedHosts.TakeExcess() is { } gone) _nodeCanvas?.Children.Remove(gone);
        _edgeLayer?.HoldAtMost(RetentionLimit);
    }

    private void RetireHost(string id, NodeHost host)
    {
        _hosts.Remove(id);
        host.Visibility = Visibility.Collapsed;
        if (_retainedHosts.Add(id, host) is { } gone) _nodeCanvas!.Children.Remove(gone);
    }

    private NodeHost? ReviveHost(string id)
    {
        if (_retainedHosts.Take(id) is not { } host) return null;
        _hosts[id] = host;
        return host;
    }

    private void ForgetRetainedHosts()
    {
        while (_retainedHosts.TakeOldest() != null)
        {
        }
    }
}
