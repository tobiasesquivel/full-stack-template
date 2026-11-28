using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Dune.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SliceRegistrationAnalyzer : DiagnosticAnalyzer
{
    private const string AddServices = "AddServices";
    private const string MapEndpoints = "MapEndpoints";
    private const string MapInternalEndpoints = "MapInternalEndpoints";

    private enum Kind
    {
        Route,
        Handler,
        HandlerWithoutTransaction,
    }

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DuneDiagnostics.SliceRegistration);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (FeatureDiscoveryAnalyzer.IsTestsProject(start.Options.AnalyzerConfigOptionsProvider.GlobalOptions))
            {
                return;
            }

            var slices = new ConcurrentBag<(Kind Kind, INamedTypeSymbol Type, string Feature, Location Location)>();
            var registrations = new ConcurrentBag<(Kind Kind, INamedTypeSymbol Type, string Feature, string Method, string Argument)>();
            start.RegisterSymbolAction(symbol => CollectSliceType(symbol, slices), SymbolKind.NamedType);
            start.RegisterOperationAction(operation => CollectRegistration(operation, registrations), OperationKind.Invocation);
            start.RegisterCompilationEndAction(end => Report(end, slices, registrations));
        });
    }

    private static void CollectSliceType(
        SymbolAnalysisContext context,
        ConcurrentBag<(Kind, INamedTypeSymbol, string, Location)> slices)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        foreach (var location in type.Locations.Where(location => location.IsInSource))
        {
            var path = DunePaths.Normalize(location.SourceTree?.FilePath);
            if (!DunePaths.TryGetSlice(path, out _) || !DunePaths.TryGetFeature(path, out var feature))
            {
                continue;
            }

            if (DunePaths.IsSliceEndpoint(path) && DuneExemptions.IsFileType(type, path))
            {
                slices.Add((Kind.Route, type, feature, location));
                return;
            }

            if (MediatorRegistrations.IsNestedHandler(type))
            {
                slices.Add((Kind.Handler, type, feature, location));
                return;
            }
        }
    }

    private static void CollectRegistration(
        OperationAnalysisContext context,
        ConcurrentBag<(Kind, INamedTypeSymbol, string, string, string)> registrations)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var path = DunePaths.Normalize(invocation.Syntax.SyntaxTree.FilePath);
        if (!IsFeatureFile(path, out var feature))
        {
            return;
        }

        if (ApiRouteAnalyzer.IsSliceEndpointMap(invocation.TargetMethod))
        {
            var argument = invocation.Arguments.FirstOrDefault()?.Syntax.ToString() ?? string.Empty;
            registrations.Add((Kind.Route, invocation.TargetMethod.ContainingType, feature, EnclosingMethod(invocation), argument));
            return;
        }

        if (MediatorRegistrations.TryReadHandler(invocation, out var handler))
        {
            var kind = MediatorRegistrations.TryRead(invocation, out _, out _) ? Kind.Handler : Kind.HandlerWithoutTransaction;
            registrations.Add((kind, handler, feature, EnclosingMethod(invocation), string.Empty));
        }
    }

    private static void Report(
        CompilationAnalysisContext context,
        ConcurrentBag<(Kind Kind, INamedTypeSymbol Type, string Feature, Location Location)> slices,
        ConcurrentBag<(Kind Kind, INamedTypeSymbol Type, string Feature, string Method, string Argument)> registrations)
    {
        foreach (var slice in slices)
        {
            if (IsRegistered(registrations, slice.Kind, slice.Type, slice.Feature))
            {
                continue;
            }

            var feature = DuneExemptions.FeatureType(context.Compilation, slice.Type, slice.Feature);
            var problem = slice.Kind == Kind.Route
                ? RouteProblem(slice.Type, slice.Feature, feature, registrations)
                : HandlerProblem(slice.Type, slice.Feature, feature, IsRegistered(registrations, Kind.HandlerWithoutTransaction, slice.Type, slice.Feature));
            var subject = slice.Kind == Kind.Route ? slice.Type.Name : slice.Type.ContainingType!.Name + "." + slice.Type.Name;
            var extra = feature?.Locations
                .Where(location => location.SourceTree is { } tree && context.Compilation.ContainsSyntaxTree(tree))
                .Take(1)
                ?? Enumerable.Empty<Location>();
            context.ReportDiagnostic(Diagnostic.Create(DuneDiagnostics.SliceRegistration, slice.Location, extra, subject, problem));
        }
    }

    private static string RouteProblem(
        INamedTypeSymbol endpoint,
        string feature,
        INamedTypeSymbol? featureType,
        ConcurrentBag<(Kind Kind, INamedTypeSymbol Type, string Feature, string Method, string Argument)> registrations)
    {
        var name = RelativeName(endpoint, feature);
        var publicLine = "\"" + name + ".Map(" + Group(registrations, feature, featureType, MapEndpoints, "api") + ");\" en " + MapEndpoints + " de " + FeatureFile(feature);
        var internalLine = "\"" + name + ".Map(" + Group(registrations, feature, featureType, MapInternalEndpoints, "internalApi") + ");\" en " + MapInternalEndpoints;
        var lines = publicLine + ", o " + internalLine + " si la ruta es interna; sin esa línea la ruta no existe";
        if (!endpoint.GetMembers("Map").OfType<IMethodSymbol>().Any(ApiRouteAnalyzer.IsSliceEndpointMap))
        {
            return "no tiene un método public static void Map(IEndpointRouteBuilder grupo) y " + feature + "Feature no lo puede registrar: declaralo y agregá " + lines;
        }

        return "no está registrado en " + feature + "Feature: agregá " + lines;
    }

    private static string HandlerProblem(INamedTypeSymbol handler, string feature, INamedTypeSymbol? featureType, bool registeredWithoutTransaction)
    {
        var services = ParameterName(featureType, AddServices, "services");
        string transaction;
        var alternatives = string.Empty;
        if (handler.ContainingType!.Name.EndsWith("Query", StringComparison.Ordinal))
        {
            transaction = MediatorRegistrations.None;
        }
        else if (DuneExemptions.Exempts(featureType, DuneExemptions.TransactionOwner))
        {
            transaction = MediatorRegistrations.None;
            alternatives = " (" + feature + "Feature maneja su transacción: DuneCheck.TransactionOwner)";
        }
        else
        {
            transaction = MediatorRegistrations.Atomic;
            alternatives = "; usá MediatorTransaction.Eager si el handler necesita la transacción de EF del outbox de Wolverine (arranca una saga), o MediatorTransaction.None si una escritura tiene que quedar aunque responda un error";
        }

        var line = "\"" + services + ".AddMediatorHandler<" + RelativeName(handler, feature) + ">(MediatorTransaction." + transaction + ");\" en " + AddServices + " de " + FeatureFile(feature) + alternatives;
        return registeredWithoutTransaction
            ? "se registra en " + feature + "Feature sin la clase de transacción escrita, y DUNE0022 y DUNE0029 la leen de esa línea: cambiala por " + line
            : "no está registrado en el mediator: agregá " + line + "; sin esa línea Wolverine no conoce el handler y el despacho falla al correr";
    }

    private static bool IsRegistered(
        ConcurrentBag<(Kind Kind, INamedTypeSymbol Type, string Feature, string Method, string Argument)> registrations,
        Kind kind,
        INamedTypeSymbol type,
        string feature) =>
        registrations.Any(registration =>
            registration.Kind == kind
            && registration.Feature.Equals(feature, StringComparison.Ordinal)
            && SymbolEqualityComparer.Default.Equals(registration.Type.OriginalDefinition, type.OriginalDefinition));

    private static string Group(
        ConcurrentBag<(Kind Kind, INamedTypeSymbol Type, string Feature, string Method, string Argument)> registrations,
        string feature,
        INamedTypeSymbol? featureType,
        string method,
        string fallback)
    {
        var groups = registrations
            .Where(registration => registration.Kind == Kind.Route
                && registration.Feature.Equals(feature, StringComparison.Ordinal)
                && registration.Method.Equals(method, StringComparison.Ordinal)
                && registration.Argument.Length > 0)
            .Select(registration => registration.Argument)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return groups.Count == 1 ? groups[0] : ParameterName(featureType, method, fallback);
    }

    private static string ParameterName(INamedTypeSymbol? featureType, string method, string fallback) =>
        featureType?.GetMembers(method).OfType<IMethodSymbol>().FirstOrDefault(candidate => candidate.Parameters.Length == 1)?.Parameters[0].Name
        ?? fallback;

    private static string RelativeName(INamedTypeSymbol type, string feature)
    {
        var full = type.ToDisplayString();
        var marker = ".Features." + feature + ".";
        var index = full.IndexOf(marker, StringComparison.Ordinal);
        return index < 0 ? full : full.Substring(index + marker.Length);
    }

    private static string FeatureFile(string feature) =>
        "backend/Features/" + feature + "/" + feature + "Feature.cs";

    private static bool IsFeatureFile(string path, out string feature) =>
        DunePaths.TryGetFeature(path, out feature)
        && DunePaths.FeatureSegments(path, feature).Length == 1
        && path.EndsWith("/" + feature + "Feature.cs", StringComparison.Ordinal);

    private static string EnclosingMethod(IOperation operation)
    {
        var symbol = operation.SemanticModel?.GetEnclosingSymbol(operation.Syntax.SpanStart);
        while (symbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction })
        {
            symbol = symbol.ContainingSymbol;
        }

        return symbol is IMethodSymbol method ? method.Name : string.Empty;
    }
}
