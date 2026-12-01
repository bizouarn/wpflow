#if NET8_0_OR_GREATER
using System.Runtime.CompilerServices;

// A library compiled against netstandard2.0, then run with it, references the "init" accessors of records
// through IsExternalInit from Wpflow.Core (see Polyfills). Without this forward to the framework's one,
// a "node with { … }" or an object initializer throws MissingMethodException there.
[assembly: TypeForwardedTo(typeof(IsExternalInit))]
#endif
