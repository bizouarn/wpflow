using System.Globalization;
using System.Runtime.CompilerServices;

namespace Wpflow.Core;

/// <summary>
///     Ports: the ViewModels of the connection points of a node, as the connectors of Nodify. A node ViewModel lists them in
///     its <c>Inputs</c> and <c>Outputs</c> collections (<see cref="NodeMappingBase.InputsPath" />), a <c>Handle</c> shows one
///     (<c>Handle.Port</c>), and the <c>Source</c> and <c>Target</c> of an edge ViewModel may hold them: the view finds the node
///     and the handle they designate.
/// </summary>
public static class FlowPorts
{
    private static readonly ConditionalWeakTable<object, string> Generated = new();
    private static int _next;

    /// <summary>
    ///     The handle id of a port: a text or a number as is; else its <c>Id</c> property; else an id generated once per object
    ///     (the same for as long as the object lives).
    /// </summary>
    public static string IdOf(object port)
    {
        if (port is string s) return s;
        var type = port.GetType();
        if (type.IsPrimitive || type.IsEnum) return Convert.ToString(port, CultureInfo.InvariantCulture) ?? "";
        if (Reflect.Text(port, "Id") is { Length: > 0 } id) return id;
        return Generated.GetValue(port, static _ => "port" + Interlocked.Increment(ref _next).ToString(CultureInfo.InvariantCulture));
    }
}
