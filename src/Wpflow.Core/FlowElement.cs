namespace Wpflow.Core;

/// <summary>
///     What a <see cref="Node" /> and an <see cref="Edge" /> have in common (React Flow's <c>Node | Edge</c>, the elements of a
///     graph): code that handles either one, such as a selection or a deletion, can be written once.
/// </summary>
public interface IFlowElement
{
    string Id { get; }
    string Type { get; }
    object? Data { get; }
    bool Selected { get; }
    bool Selectable { get; }
    bool Deletable { get; }
    bool Hidden { get; }
    int? ZIndex { get; }
    string? AriaLabel { get; }
}
