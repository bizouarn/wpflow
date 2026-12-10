using System.Reflection;
using System.Runtime.CompilerServices;
using DocsSite.Compiler;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Services;

namespace DocsSite.Playground;

/// <summary>An error of the edited code, at a line and a column of the example (1-based; 0 when it is elsewhere).</summary>
public sealed record CodeError(int Line, int Column, string Message);

/// <summary>The compiled component, or what prevents it: errors of the code, or a failure of the compiler.</summary>
public sealed record RunOutcome(Type? Component, IReadOnlyList<CodeError> Errors, string? Failure = null);

/// <summary>
///     Compiles an edited example in the browser. The compiler (Razor, Roslyn and the assemblies an example compiles against,
///     several megabytes) is downloaded at the first run only, then kept for the next ones.
/// </summary>
public sealed class ExampleRunner(LazyAssemblyLoader loader)
{
    // The same files as the BlazorWebAssemblyLazyLoad items of docs-site.csproj.
    private static readonly string[] CompilerFiles =
    [
        "Microsoft.CodeAnalysis.wasm", "Microsoft.CodeAnalysis.CSharp.wasm", "Microsoft.AspNetCore.Razor.Language.wasm",
        "Microsoft.CodeAnalysis.Razor.wasm", "DocsSite.Compiler.wasm"
    ];

    private Task<object>? _compiler; // an ExampleCompiler, typed object: its assembly is not loaded yet

    /// <summary>Compiles <paramref name="source" />, the code of the component <paramref name="name" />.</summary>
    /// <param name="status">Told what is being done; each step holds the only thread of the page, so the caller draws it first.</param>
    public async Task<RunOutcome> RunAsync(string source, string name, Func<string, Task> status)
    {
        if (_compiler is null || _compiler.IsFaulted) _compiler = LoadAsync(status);
        object compiler;
        try
        {
            compiler = await _compiler;
        }
        catch (Exception e)
        {
            return new RunOutcome(null, [], $"The compiler could not be loaded: {e.Message}");
        }

        await status("Compiling…");
        try
        {
            var (assembly, errors) = Compile(compiler, source, name);
            if (assembly == null) return new RunOutcome(null, errors);
            var type = Assembly.Load(assembly).GetTypes()
                .FirstOrDefault(t => t.Name == name && typeof(IComponent).IsAssignableFrom(t));
            return type == null
                ? new RunOutcome(null, [], $"The code no longer declares the component {name}.")
                : new RunOutcome(type, []);
        }
        catch (Exception e)
        {
            return new RunOutcome(null, [], $"The compiler failed: {e.Message}");
        }
    }

    private async Task<object> LoadAsync(Func<string, Task> status)
    {
        await status("Downloading the compiler…");
        await loader.LoadAssembliesAsync(CompilerFiles);
        await status("Preparing the compiler…");
        return CreateCompiler(Imports());
    }

    // Each step that names a type of the compiler is a method of its own, called once its assembly is loaded.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object CreateCompiler(string imports) => new ExampleCompiler(imports);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (byte[]? Assembly, IReadOnlyList<CodeError> Errors) Compile(object compiler, string source, string name)
    {
        var result = ((ExampleCompiler)compiler).Compile(source, name);
        return (result.Assembly, result.Errors.Select(e => new CodeError(e.Line, e.Column, e.Message)).ToList());
    }

    // The usings of the site, without its own namespaces: an example only uses the library.
    private static string Imports()
    {
        using var stream = typeof(ExampleRunner).Assembly.GetManifestResourceStream("source/_Imports.razor")!;
        using var reader = new StreamReader(stream);
        return string.Join('\n', reader.ReadToEnd().Split('\n').Where(line => !line.Contains("DocsSite")));
    }
}
