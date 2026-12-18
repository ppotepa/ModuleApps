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
            var module = c.GetTypeByMetadataName("Modules.IAppModule");
            if (module is null) return;
            var definitions = c.Assembly.GlobalNamespace.GetNamespaceTypes()
                .Where(t => t.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, module))).ToArray();
            if (definitions.Length == 0) return;
            var register = module.GetMembers("Register").OfType<IMethodSymbol>().Single();
            var featureRegister = c.GetTypeByMetadataName("Modules.IFeature")?.GetMembers("Register").OfType<IMethodSymbol>().Single();
            var messages = c.GetTypeByMetadataName("Modules.IMessageBuilder");
            var registrations = new System.Collections.Concurrent.ConcurrentBag<IMethodSymbol>();
            var consumers = new System.Collections.Concurrent.ConcurrentBag<IParameterSymbol>();
            start.RegisterOperationAction(ctx =>
            {
                var call = ((Microsoft.CodeAnalysis.Operations.IInvocationOperation)ctx.Operation).TargetMethod;
                bool Implements(IMethodSymbol? method) => method != null && SymbolEqualityComparer.Default.Equals(
                    ctx.ContainingSymbol, ctx.ContainingSymbol.ContainingType?.FindImplementationForInterfaceMember(method));
                if ((Implements(register) || Implements(featureRegister)) &&
                    SymbolEqualityComparer.Default.Equals(call.ContainingType, messages) &&
                    call.Name is "Require" or "Publish")
                    registrations.Add(call);
            }, OperationKind.Invocation);
            start.RegisterCompilationEndAction(end =>
            {
                foreach (var p in consumers)
                {
                    var type = (INamedTypeSymbol)p.Type;
                    var method = type.Name == "IClient" ? "Require" : "Publish";
                    if (!registrations.Any(r => r.Name == method &&
                        SymbolEqualityComparer.Default.Equals(r.TypeArguments[0], type.TypeArguments[0])))
                        end.ReportDiagnostic(Diagnostic.Create(Undeclared, p.Locations.FirstOrDefault(), method, type.TypeArguments[0].Name));
                }
                foreach (var reference in c.SourceModule.ReferencedAssemblySymbols)
                    if (reference.Name is "Core" or "Hosting" || reference.Modules.Any(m => m.ReferencedAssemblies.Any(a => a.Name == "Abstractions")) && reference.GlobalNamespace.GetNamespaceTypes()
                        .Any(t => !t.IsAbstract && t.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, module))))
                        end.ReportDiagnostic(Diagnostic.Create(Forbidden, Location.None, reference.Name));
            });
            start.RegisterSymbolAction(ctx =>
            {
                var p = (IParameterSymbol)ctx.Symbol;
                if (p.Type is not INamedTypeSymbol t || !t.IsGenericType || t.ContainingNamespace.ToDisplayString() != "Modules") return;
                if (t.Name is "IClient" or "IPublisher" or "IRecipientPublisher") consumers.Add(p);
            }, SymbolKind.Parameter);
        });
    }
}
internal static class Symbols
{
    internal static IEnumerable<INamedTypeSymbol> GetNamespaceTypes(this INamespaceSymbol ns) =>
        ns.GetTypeMembers().Concat(ns.GetNamespaceMembers().SelectMany(child => child.GetNamespaceTypes()));
}
