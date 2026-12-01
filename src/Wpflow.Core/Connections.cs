namespace Wpflow.Core;

/// <summary>Connection mode (<c>connectionMode</c>): <c>Strict</c> = source to target only; <c>Loose</c> = any handle to any handle.</summary>
public enum ConnectionMode
{
    Strict,
    Loose
}

public static class Connections
{
    /// <summary>Can the starting handle connect to a handle of type <paramref name="to" />?</summary>
    public static bool AreTypesCompatible(HandleType from, HandleType to, ConnectionMode mode) =>
        mode == ConnectionMode.Loose || from != to;

    /// <summary>
    ///     Builds the connection, oriented source → target. As in xyflow, the orientation depends only on the type of the
    ///     <b>starting</b> handle: a "target" start gives a reversed connection.
    /// </summary>
    public static Connection Create(string fromNode, string? fromHandle, HandleType fromType,
        string toNode, string? toHandle) =>
        fromType == HandleType.Source
            ? new Connection(fromNode, toNode, fromHandle, toHandle)
            : new Connection(toNode, fromNode, toHandle, fromHandle);

    /// <summary>A connection is valid if it is accepted by the user predicate (if there is one).</summary>
    public static bool IsValid(Connection connection, Func<Connection, bool>? isValidConnection) =>
        isValidConnection?.Invoke(connection) ?? true;
}
