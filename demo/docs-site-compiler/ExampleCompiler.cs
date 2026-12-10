using System.IO.Compression;
using Microsoft.AspNetCore.Razor.Language;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Razor;

namespace DocsSite.Compiler;

/// <summary>An error of the code, at a line and a column of the Razor file (1-based; 0 when it is not in that file).</summary>
public sealed record CompileError(int Line, int Column, string Message);

/// <summary>The compiled assembly, or <c>null</c> with the errors that prevent it.</summary>
public sealed record CompileResult(byte[]? Assembly, IReadOnlyList<CompileError> Errors);

/// <summary>
///     Compiles a Razor component as the SDK does, in the browser: the Razor compiler turns it into C#, Roslyn turns that into
///     an assembly. The components, attributes and directives come from the same assemblies as those the site compiles against,
///     embedded in this one. Creating it reads them and lists the components they declare: a few seconds, once.
/// </summary>
public sealed class ExampleCompiler
{
    // The implicit usings of the SDK (ImplicitUsings), which the site compiles with.
    private static readonly string GlobalUsings = string.Concat(new[]
    {
        "System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading",
        "System.Threading.Tasks"
    }.Select(n => $"global using global::{n};\n"));

    private readonly IReadOnlyList<MetadataReference> _references;
    private readonly IReadOnlyList<TagHelperDescriptor> _tagHelpers;
    private readonly RazorProjectEngine _engine;
    private readonly RazorSourceDocument _imports;
    private readonly CSharpParseOptions _parseOptions = new(LanguageVersion.CSharp12);
    private readonly SyntaxTree _globalUsings;
    private int _count;

    /// <param name="imports">The <c>_Imports.razor</c> applied to the example: its <c>@using</c> directives.</param>
    public ExampleCompiler(string imports)
    {
        _references = ReadReferences();
        _engine = RazorProjectEngine.Create(
            RazorConfiguration.Create(RazorLanguageVersion.Version_6_0, "Default", [], false),
            RazorProjectFileSystem.Create("/"),
            builder =>
            {
                builder.SetRootNamespace("DocsSite.Playground");
                builder.SetCSharpLanguageVersion(LanguageVersion.CSharp12);
                builder.Features.Add(new DefaultMetadataReferenceFeature { References = _references });
                builder.Features.Add(new CompilationTagHelperFeature());
                CompilerFeatures.Register(builder);
            });
        _tagHelpers = _engine.Engine.Features.OfType<ITagHelperFeature>().First().GetDescriptors();
        _imports = RazorSourceDocument.Create(imports, "_Imports.razor");
        _globalUsings = CSharpSyntaxTree.ParseText(GlobalUsings, _parseOptions, "GlobalUsings.cs");
    }

    /// <summary>Assemblies the code is compiled against.</summary>
    public int ReferenceCount => _references.Count;

    /// <summary>Components, attributes and directives known to the Razor compiler.</summary>
    public int TagHelperCount => _tagHelpers.Count;

    /// <summary>Compiles <paramref name="source" />, the content of a file named <paramref name="componentName" />.razor.</summary>
    public CompileResult Compile(string source, string componentName)
    {
        var name = $"{componentName}.razor";
        var document = RazorSourceDocument.Create(source, new RazorSourceDocumentProperties(name, name));
        var code = _engine.Process(document, FileKinds.Component, [_imports], _tagHelpers);
        var csharp = code.GetCSharpDocument();

        var errors = csharp.Diagnostics
            .Where(d => d.Severity == RazorDiagnosticSeverity.Error)
            .Select(d => new CompileError(d.Span.LineIndex + 1, d.Span.CharacterIndex + 1, d.GetMessage()))
            .ToList();
        if (errors.Count > 0) return new CompileResult(null, errors);

        var tree = CSharpSyntaxTree.ParseText(csharp.GeneratedCode, _parseOptions, name);
        var compilation = CSharpCompilation.Create($"Example{++_count}", [_globalUsings, tree], _references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable,
                optimizationLevel: OptimizationLevel.Release,
                concurrentBuild: false)); // a single thread in the browser
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        if (result.Success) return new CompileResult(output.ToArray(), []);

        return new CompileResult(null, result.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d =>
            {
                var span = d.Location.GetMappedLineSpan();
                var inFile = span.IsValid && span.Path == name;
                return new CompileError(inFile ? span.StartLinePosition.Line + 1 : 0,
                    inFile ? span.StartLinePosition.Character + 1 : 0, $"{d.Id}: {d.GetMessage()}");
            })
            .OrderBy(e => e.Line == 0).ThenBy(e => e.Line)
            .ToList());
    }

    private static List<MetadataReference> ReadReferences()
    {
        using var resource = typeof(ExampleCompiler).Assembly.GetManifestResourceStream("references.gz")!;
        using var zip = new GZipStream(resource, CompressionMode.Decompress);
        using var reader = new BinaryReader(zip);
        var list = new List<MetadataReference>();
        for (var count = reader.ReadInt32(); count > 0; count--)
        {
            var name = reader.ReadString();
            var bytes = reader.ReadBytes(reader.ReadInt32());
            list.Add(MetadataReference.CreateFromImage(bytes, filePath: name));
        }

        return list;
    }
}
