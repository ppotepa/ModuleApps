using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ModuleAnalyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BoundaryAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Undeclared = new("MOD003", "Undeclared operation",
        "Missing {0} for {1} in module manifest", "Architecture", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor Forbidden = new("MOD002", "Implementation reference",
        "Module cannot reference implementation assembly {0}", "Architecture", DiagnosticSeverity.Error, true);
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Undeclared, Forbidden];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var c = start.Compilation;
            var module = c.GetTypeByMetadataName("Modules.IApplicationModule");
            if (module is null) return;
            var definitions = c.Assembly.GlobalNamespace.GetNamespaceTypes()
                .Where(t => t.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, module))).ToArray();
            if (definitions.Length == 0) return;
            var attributes = definitions.SelectMany(t => t.GetAttributes()).ToArray();
            start.RegisterCompilationEndAction(end =>
            {
                foreach (var reference in c.SourceModule.ReferencedAssemblySymbols)
                    if (reference.Name == "Core" || reference.Modules.Any(m => m.ReferencedAssemblies.Any(a => a.Name == "Abstractions")) && reference.GlobalNamespace.GetNamespaceTypes()
                        .Any(t => !t.IsAbstract && t.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, module))))
                        end.ReportDiagnostic(Diagnostic.Create(Forbidden, Location.None, reference.Name));
            });
            start.RegisterSymbolAction(ctx =>
            {
                var p = (IParameterSymbol)ctx.Symbol;
                if (p.Type is not INamedTypeSymbol t || !t.IsGenericType || t.ContainingNamespace.ToDisplayString() != "Modules") return;
                var kind = t.Name switch { "IClient" => "RequiresAttribute", "IPublisher" => "PublishesAttribute", _ => null };
                if (kind != null && !attributes.Any(a => a.AttributeClass?.Name == kind &&
                    SymbolEqualityComparer.Default.Equals(a.AttributeClass.TypeArguments[0], t.TypeArguments[0])))
                    ctx.ReportDiagnostic(Diagnostic.Create(Undeclared, p.Locations.FirstOrDefault(), kind, t.TypeArguments[0].Name));
            }, SymbolKind.Parameter);
        });
    }
}
internal static class Symbols
{
    internal static IEnumerable<INamedTypeSymbol> GetNamespaceTypes(this INamespaceSymbol ns) =>
        ns.GetTypeMembers().Concat(ns.GetNamespaceMembers().SelectMany(child => child.GetNamespaceTypes()));
}
