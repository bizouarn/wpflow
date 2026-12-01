// The test classes run in parallel, six at a time (measured on an 8-logical-core, 32 GB machine): each
// starts its application and its browser.
// Beyond that, the machine saturates and the SignalR circuits drop. The time-sensitive tests (latency, cuts) or very
// heavy ones (graphs of 200 tables) are in the "isolated" collection, run on its own, after the others.
// Less on a smaller machine, or only one to hunt an unstable test: "-- xUnit.MaxParallelThreads=1".
[assembly: CollectionBehavior(MaxParallelThreads = 6)]

namespace Wpflow.Blazor.E2E;

/// <summary>The tests that do not share the machine with any other.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Isolated
{
    public const string Name = "isolated";
}
