using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Wpflow.Core;

namespace Wpflow.Blazor.Tests;

/// <summary>The view loads its script after its first render: it may be removed before the script arrives.</summary>
public class ScriptLoadingTests : BunitContext
{
    private sealed class Module : IJSObjectReference
    {
        public readonly List<string> Calls = [];
        public bool Disposed;

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add(identifier);
            return ValueTask.FromResult(default(TValue)!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    // The browser: the script arrives when the test says so; every other call does nothing.
    private sealed class Browser : IJSRuntime
    {
        public readonly TaskCompletionSource<IJSObjectReference> Script = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            identifier == "import" ? new ValueTask<TValue>(Script.Task.ContinueWith(t => (TValue)t.Result))
                : ValueTask.FromResult(default(TValue)!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }

    [Fact]
    public async Task A_view_removed_while_its_script_loads_attaches_nothing_and_releases_the_script()
    {
        var browser = new Browser();
        Services.AddSingleton<IJSRuntime>(browser);
        Render<FlowView>(p => p.Add(f => f.Nodes, [new Node("a", new XYPosition(0, 0))]));

        await DisposeComponentsAsync(); // the page changed at once: the element of the view is gone
        var module = new Module();
        browser.Script.SetResult(module);

        for (var i = 0; i < 100 && !module.Disposed; i++) await Task.Delay(10);
        Assert.True(module.Disposed);
        Assert.Empty(module.Calls); // no "attach" to an element that no longer exists
    }
}
