using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Wpflow.Core;

namespace Wpflow.Blazor.Tests;

/// <summary>
///     The loop that (un)hooks the size observation of the nodes waits for the JS bridge. During this wait a
///     render can add or remove nodes: the loop must work on a copy, without raising an exception.
/// </summary>
public sealed class ObserveNodesTests : FlowViewTestContext
{
    private static readonly Node C = new("c", new XYPosition(600, 0), Data: "C");

    /// <summary>
    ///     Holds the <c>observeNodes</c> calls until <see cref="Release" />, like a real JS round trip. Wraps the bridge
    ///     of the test; the other calls pass unchanged.
    /// </summary>
    private sealed class GatedJSRuntime(IJSRuntime inner, Gate gate) : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            var result = await inner.InvokeAsync<TValue>(identifier, cancellationToken, args);
            return result is IJSObjectReference module ? (TValue)(object)new GatedModule(module, gate) : result;
        }
    }

    private sealed class GatedModule(IJSObjectReference inner, Gate gate) : IJSObjectReference
    {
        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => await InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "observeNodes") await gate.Task;
            return await inner.InvokeAsync<TValue>(identifier, cancellationToken, args);
        }

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private sealed class Gate
    {
        private readonly TaskCompletionSource _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Task => _tcs.Task;
        public void Release() => _tcs.TrySetResult();
    }

    /// <summary>Keeps the errors that Blazor logs: an exception in OnAfterRenderAsync is not rethrown to the test.</summary>
    private sealed class ErrorLog : ILoggerProvider, ILogger
    {
        public List<Exception> Errors { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error && exception != null) Errors.Add(exception);
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public async Task Rendering_more_nodes_while_one_is_observed_does_not_break_the_observe_loop()
    {
        var log = new ErrorLog();
        Services.AddLogging(b => b.ClearProviders().AddProvider(log));
        var gate = new Gate();
        Services.AddSingleton<IJSRuntime>(_ => new GatedJSRuntime(JSInterop.JSRuntime, gate));

        var cut = Render<FlowView>(p => p
            .Add(f => f.Nodes, (IReadOnlyList<Node>)[A])
            .Add(f => f.Edges, (IReadOnlyList<Edge>)[])
            .Add(f => f.FitViewOnInit, false));

        // The observation of "a" waits: a render replaces the content of _renderedIds with a, b and c.
        cut.Render(p => p.Add(f => f.Nodes, (IReadOnlyList<Node>)[A, B, C]));
        gate.Release();
        await Task.Delay(200);
        await cut.InvokeAsync(() => { });

        Assert.Empty(log.Errors);
        Assert.Contains(JSInterop.Invocations, i => i.Identifier == "observeNodes" && ((IEnumerable<string>)i.Arguments[1]!).Contains("c"));
    }
}
