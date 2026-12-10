// Shared by both views, not public: see ViewLogic.cs.

namespace Wpflow.Core;

/// <summary>
///     The asynchronous validation (<c>IsValidConnectionAsync</c>) of a connection, in progress or answered: <see cref="Result" /> is
///     set as soon as the answer is known. A view holds the current one in a field and goes through <see cref="Begin" /> and
///     <see cref="Cancel" />, so that a wire that keeps hovering the same handle asks only once.
/// </summary>
internal sealed class AsyncValidation
{
    private AsyncValidation(Connection connection) => Connection = connection;

    public Connection Connection { get; }
    public CancellationTokenSource Cts { get; } = new();
    public Task<bool> Task { get; private set; } = null!;
    public bool? Result { get; set; }

    /// <summary>
    ///     The validation of <paramref name="connection" />: the current one if it is for the same connection, otherwise a new one
    ///     started by <paramref name="run" /> after the current one is cancelled.
    /// </summary>
    public static AsyncValidation Begin(ref AsyncValidation? current, Connection connection, Func<AsyncValidation, Task<bool>> run)
    {
        if (current is { } same && same.Connection == connection) return same;
        Cancel(ref current);
        var validation = new AsyncValidation(connection);
        current = validation;
        validation.Task = run(validation);
        return validation;
    }

    /// <summary>Cancels the current validation, if any: its answer will be ignored.</summary>
    public static void Cancel(ref AsyncValidation? current)
    {
        if (current is not { } validation) return;
        current = null;
        validation.Cts.Cancel();
        validation.Cts.Dispose();
    }
}
