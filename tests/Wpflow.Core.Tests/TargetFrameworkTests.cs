#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;
using Wpflow.Core;

namespace Wpflow.Core.Tests;

public class TargetFrameworkTests
{
    // Without this forward, a library compiled against netstandard2.0 crashes here on "node with { … }".
    [Fact]
    public void IsExternalInit_is_forwarded_for_netstandard_libraries() =>
        Assert.Contains(typeof(IsExternalInit), typeof(Node).Assembly.GetForwardedTypes());
}
#endif
