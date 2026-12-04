using Microsoft.JSInterop;

namespace BenchWeb;

/// <summary>Called by the runner through <c>DotNet.invokeMethodAsync</c>: the memory diagnostics of the page.</summary>
public static class BenchMemory
{
    /// <summary>The bytes allocated on the managed heap since the page started.</summary>
    [JSInvokable]
    public static long Allocated() => GC.GetTotalAllocatedBytes(true);

    /// <summary>The managed heap after a full collection.</summary>
    [JSInvokable]
    public static long Managed()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(true);
    }
}
