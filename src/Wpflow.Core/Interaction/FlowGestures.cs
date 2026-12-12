using System.ComponentModel;
using System.Globalization;
using System.Text;

namespace Wpflow.Core;

/// <summary>Modifier keys of a <see cref="FlowGesture" />.</summary>
[Flags]
public enum FlowModifiers
{
    None = 0,
    Shift = 1,
    Control = 2,
    Alt = 4,

    /// <summary>The Windows key, or Command on a Mac (Blazor).</summary>
    Meta = 8
}

/// <summary>
///     A press of the left mouse button with exactly these modifier keys held, after <see cref="Clicks" /> clicks (2: a
///     double-click), like a <c>MouseGesture</c> of Nodify. As text: <c>"Alt+Click"</c>, <c>"Ctrl+Shift+Click"</c>,
///     <c>"DoubleClick"</c>, <c>"Alt+DoubleClick"</c>.
/// </summary>
[TypeConverter(typeof(FlowGestureConverter))]
public sealed record FlowGesture(FlowModifiers Modifiers = FlowModifiers.None, int Clicks = 1)
{
    /// <summary>A plain click.</summary>
    public static FlowGesture Click { get; } = new();

    /// <summary>A plain double-click.</summary>
    public static FlowGesture DoubleClick { get; } = new(Clicks: 2);

    /// <summary>Does a press with <paramref name="held" /> held, at its <paramref name="clicks" />-th click, make this gesture?</summary>
    public bool Matches(FlowModifiers held, int clicks = 1) => held == Modifiers && clicks == Clicks;

    /// <summary>Reads <c>"Alt+Click"</c>, <c>"Ctrl+DoubleClick"</c>… (case ignored; <c>Ctrl</c>, <c>Win</c> and <c>Cmd</c> are accepted).</summary>
    /// <exception cref="FormatException">An unknown word, or no <c>Click</c> / <c>DoubleClick</c> at the end.</exception>
    public static FlowGesture Parse(string text)
    {
        var parts = text.Split('+');
        var modifiers = FlowModifiers.None;
        for (var i = 0; i < parts.Length - 1; i++)
            modifiers |= parts[i].Trim().ToLowerInvariant() switch
            {
                "shift" => FlowModifiers.Shift,
                "ctrl" or "control" => FlowModifiers.Control,
                "alt" => FlowModifiers.Alt,
                "meta" or "win" or "windows" or "cmd" or "command" => FlowModifiers.Meta,
                _ => throw new FormatException($"Unknown modifier key '{parts[i].Trim()}' in the gesture '{text}'.")
            };
        var clicks = parts[parts.Length - 1].Trim().ToLowerInvariant() switch
        {
            "click" => 1,
            "doubleclick" => 2,
            _ => throw new FormatException($"The gesture '{text}' must end with Click or DoubleClick.")
        };
        return new FlowGesture(modifiers, clicks);
    }

    /// <summary>The text that <see cref="Parse" /> reads, as <c>"Ctrl+Alt+Click"</c>.</summary>
    public override string ToString()
    {
        var b = new StringBuilder();
        if (Modifiers.HasFlag(FlowModifiers.Control)) b.Append("Ctrl+");
        if (Modifiers.HasFlag(FlowModifiers.Shift)) b.Append("Shift+");
        if (Modifiers.HasFlag(FlowModifiers.Alt)) b.Append("Alt+");
        if (Modifiers.HasFlag(FlowModifiers.Meta)) b.Append("Meta+");
        return b.Append(Clicks == 2 ? "DoubleClick" : "Click").ToString();
    }
}

/// <summary>
///     The table of the editing gestures that are not settings of their own, like <c>EditorGestures.Mappings</c> of Nodify. A <c>null</c>
///     gesture turns its action off. Change it with <c>with</c>, or as text in XAML and in settings:
///     <code>flow.Gestures = FlowGestureMap.Default with { CutEdges = FlowGesture.Parse("Ctrl+Alt+Click"), SplitEdge = FlowGesture.DoubleClick };</code>
///     <code>&lt;flow:FlowView Gestures="CutEdges=Ctrl+Alt+Click; SplitEdge=DoubleClick" /&gt;</code>
/// </summary>
/// <remarks>
///     The other gestures have their own settings: <c>SelectionKey</c>, <c>MultiSelectionKey</c>, <c>PanActivationKey</c>,
///     <c>ZoomActivationKey</c>, <c>DeleteKeys</c>, <c>PanOnDrag</c>, <c>ZoomOnDoubleClick</c>, <c>ConnectOnClick</c>. When a press makes
///     several gestures, the pan key wins, then disconnecting a handle (on a handle) or cutting (on the background), then box selection.
/// </remarks>
[TypeConverter(typeof(FlowGestureMapConverter))]
public sealed record FlowGestureMap
{
    /// <summary>The gestures of Nodify: Alt + drag on the background cuts, Alt + click on a handle disconnects, no edge splitting.</summary>
    public static FlowGestureMap Default { get; } = new();

    /// <summary>
    ///     Pressed on the background and dragged: draws the cutting line, which deletes the edges it crosses (<c>CutEdges</c>).
    ///     Default <c>Alt+Click</c>.
    /// </summary>
    public FlowGesture? CutEdges { get; init; } = new(FlowModifiers.Alt);

    /// <summary>On a handle: deletes the edges that end at it (<c>DisconnectHandle</c>). Default <c>Alt+Click</c>.</summary>
    public FlowGesture? DisconnectHandle { get; init; } = new(FlowModifiers.Alt);

    /// <summary>
    ///     On an edge: puts a reroute point under the pointer (<c>SplitEdge</c>). Default <c>null</c> (off); Nodify uses
    ///     <see cref="FlowGesture.DoubleClick" />. A single click splits on release, after the click events.
    /// </summary>
    public FlowGesture? SplitEdge { get; init; }

    /// <summary>
    ///     Reads <c>"CutEdges=Ctrl+Alt+Click; SplitEdge=DoubleClick; DisconnectHandle=None"</c>: the gestures not named keep their default;
    ///     <c>None</c> turns one off.
    /// </summary>
    /// <exception cref="FormatException">An unknown gesture name or an invalid gesture.</exception>
    public static FlowGestureMap Parse(string text)
    {
        var map = Default;
        foreach (var entry in text.Split(';'))
        {
            if (entry.Trim().Length == 0) continue;
            var pair = entry.Split('=');
            if (pair.Length != 2) throw new FormatException($"'{entry.Trim()}' is not a 'Name=Gesture' pair.");
            var value = pair[1].Trim();
            var gesture = value.Equals("None", StringComparison.OrdinalIgnoreCase) ? null : FlowGesture.Parse(value);
            map = pair[0].Trim().ToLowerInvariant() switch
            {
                "cutedges" => map with { CutEdges = gesture },
                "disconnecthandle" => map with { DisconnectHandle = gesture },
                "splitedge" => map with { SplitEdge = gesture },
                _ => throw new FormatException($"Unknown gesture '{pair[0].Trim()}': CutEdges, DisconnectHandle or SplitEdge.")
            };
        }

        return map;
    }

    /// <summary>The text that <see cref="Parse" /> reads, every gesture named.</summary>
    public override string ToString() =>
        $"CutEdges={Text(CutEdges)}; DisconnectHandle={Text(DisconnectHandle)}; SplitEdge={Text(SplitEdge)}";

    private static string Text(FlowGesture? gesture) => gesture?.ToString() ?? "None";
}

/// <summary>Reads a <see cref="FlowGesture" /> from its text (XAML, settings).</summary>
public sealed class FlowGestureConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) =>
        value is string text ? FlowGesture.Parse(text) : base.ConvertFrom(context, culture, value);
}

/// <summary>Reads a <see cref="FlowGestureMap" /> from its text (XAML, settings).</summary>
public sealed class FlowGestureMapConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) =>
        value is string text ? FlowGestureMap.Parse(text) : base.ConvertFrom(context, culture, value);
}
