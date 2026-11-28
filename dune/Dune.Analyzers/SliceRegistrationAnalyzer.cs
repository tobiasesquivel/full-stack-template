using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Dune.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SliceRegistrationAnalyzer : DiagnosticAnalyzer
{
    private const string AddServices = "AddServices";
    private const string MapEndpoints = "MapEndpoints";
    private const string MapInternalEndpoints = "MapInternalEndpoints";
    private const string MessagingNamespace = "TemplateApp.Infrastructure.Messaging";
    private const string TransactionType = "MediatorTransaction";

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
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (FeatureDiscoveryAnalyzer.IsTestsProject(start.Options.AnalyzerConfigOptionsProvider.GlobalOptions))
            {
                return;
            }

            var state = new State();
            start.RegisterSymbolAction(symbol => CollectSliceType(symbol, state), SymbolKind.NamedType);
            start.RegisterOperationAction(operation => CollectInvocation(operation, state), OperationKind.Invocation);
            start.RegisterOperationAction(operation => CollectGroup(operation, state), OperationKind.VariableDeclarator);
            start.RegisterSemanticModelAction(model => CollectScope(model, state));
            start.RegisterCompilationEndAction(end => Report(end, state));
        });
    }

    private static void CollectSliceType(SymbolAnalysisContext context, State state)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        var kind = (Kind?)null;
        var feature = string.Empty;
        var locations = new List<Location>();
        foreach (var location in type.Locations.Where(location => location.IsInSource))
        {
            var path = DunePaths.Normalize(location.SourceTree?.FilePath);
            if (!DunePaths.TryGetSlice(path, out _) || !DunePaths.TryGetFeature(path, out var candidate))
            {
                continue;
            }

            if (DunePaths.IsSliceEndpoint(path) && DuneExemptions.IsFileType(type, path))
            {
                kind = Kind.Route;
            }
            else if (MediatorRegistrations.IsNestedHandler(type))
            {
                kind ??= Kind.Handler;
            }
            else
            {
                continue;
            }

            feature = feature.Length == 0 ? candidate : feature;
            locations.Add(location);
        }

        if (kind is { } found)
        {
            var written = locations.FirstOrDefault(location => !LooksGenerated(location.SourceTree!)) ?? locations[0];
            state.Slices.Add((found, type, feature, written));
        }
    }

    private static void CollectInvocation(OperationAnalysisContext context, State state)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var path = DunePaths.Normalize(invocation.Syntax.SyntaxTree.FilePath);
        if (!IsFeatureFile(path, out var feature)
            || !TryEnclosingMethod(invocation, out var method)
            || !IsReachable(invocation, context.CancellationToken))
        {
            return;
        }

        var target = invocation.TargetMethod;
        if (SymbolEqualityComparer.Default.Equals(target.ContainingType?.OriginalDefinition, method.ContainingType.OriginalDefinition))
        {
            state.Calls.Add((method.OriginalDefinition, target.OriginalDefinition));
            return;
        }

        if (ApiRouteAnalyzer.IsSliceEndpointMap(target))
        {
            var argument = invocation.Arguments.FirstOrDefault()?.Value;
            while (argument is IConversionOperation conversion)
            {
                argument = conversion.Operand;
            }

            var group = argument is ILocalReferenceOperation or IParameterReferenceOperation ? argument.Syntax.ToString() : string.Empty;
            state.Registrations.Add((Kind.Route, target.ContainingType!, feature, method.OriginalDefinition, group, string.Empty));
            return;
        }

        if (MediatorRegistrations.TryReadHandler(invocation, out var handler))
        {
            var readable = MediatorRegistrations.TryRead(invocation, out _, out _);
            state.Registrations.Add((
                readable ? Kind.Handler : Kind.HandlerWithoutTransaction,
                handler,
                feature,
                method.OriginalDefinition,
                string.Empty,
                readable ? string.Empty : ConstantTransaction(invocation)));
        }
    }

    private static void CollectGroup(OperationAnalysisContext context, State state)
    {
        var declarator = (IVariableDeclaratorOperation)context.Operation;
        var path = DunePaths.Normalize(declarator.Syntax.SyntaxTree.FilePath);
        if (IsFeatureFile(path, out var feature)
            && TryEnclosingMethod(declarator, out var method)
            && method.Name.Equals(MapEndpoints, StringComparison.Ordinal)
            && declarator.Symbol.Type is INamedTypeSymbol { Name: "RouteGroupBuilder" })
        {
            state.Groups.Add((feature, declarator.Symbol.Name));
        }
    }

    private static void CollectScope(SemanticModelAnalysisContext context, State state)
    {
        var model = context.SemanticModel;
        var path = DunePaths.Normalize(model.SyntaxTree.FilePath);
        if (!IsFeatureFile(path, out var feature))
        {
            return;
        }

        foreach (var declaration in model.SyntaxTree.GetRoot(context.CancellationToken).DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (!declaration.Identifier.Text.Equals(AddServices, StringComparison.Ordinal)
                || model.GetDeclaredSymbol(declaration, context.CancellationToken) is not IMethodSymbol { Parameters.Length: 1 } method)
            {
                continue;
            }

            var position = declaration.ParameterList.SpanStart;
            var missing = new List<string>();
            if (!model.LookupSymbols(position, method.Parameters[0].Type, "AddMediatorHandler", includeReducedExtensionMethods: true).Any())
            {
                missing.Add(MessagingNamespace);
            }

            if (!model.LookupNamespacesAndTypes(position, name: TransactionType).Any())
            {
                var transaction = model.Compilation.GetTypeByMetadataName(MessagingNamespace + ".Mediator." + TransactionType)
                    ?? model.Compilation.GetTypeByMetadataName(MessagingNamespace + "." + TransactionType);
                missing.Add(transaction is null ? MessagingNamespace + ".Mediator" : DuneSymbols.NamespaceOf(transaction));
            }

            state.MissingUsings[feature] = missing;
        }
    }

    private static void Report(CompilationAnalysisContext context, State state)
    {
        var registrations = state.Registrations.ToList();
        var calls = state.Calls.ToList();
        foreach (var slice in state.Slices)
        {
            var feature = DuneExemptions.FeatureType(context.Compilation, slice.Type, slice.Feature);
            var roots = slice.Kind == Kind.Route ? new[] { MapEndpoints, MapInternalEndpoints } : new[] { AddServices };
            var reachable = Reachable(feature, roots, calls);
            if (IsRegistered(registrations, reachable, slice.Kind, slice.Type, slice.Feature))
            {
                continue;
            }

            var problem = slice.Kind == Kind.Route
                ? RouteProblem(slice.Type, slice.Feature, feature, registrations, state)
                : HandlerProblem(slice.Type, slice.Feature, feature, registrations, reachable, state);
            var subject = slice.Kind == Kind.Route ? slice.Type.Name : slice.Type.ContainingType!.Name + "." + slice.Type.Name;
            var extra = feature?.Locations
                .Where(location => location.SourceTree is { } tree && context.Compilation.ContainsSyntaxTree(tree))
                .Take(1)
                ?? Enumerable.Empty<Location>();
            context.ReportDiagnostic(Diagnostic.Create(DuneDiagnostics.SliceRegistration, slice.Location, extra, subject, problem));
        }
    }

    private static HashSet<IMethodSymbol> Reachable(INamedTypeSymbol? feature, string[] roots, List<(IMethodSymbol Caller, IMethodSymbol Callee)> calls)
    {
        var reached = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        if (feature is null)
        {
            return reached;
        }

        var pending = new Stack<IMethodSymbol>(feature.GetMembers()
            .OfType<IMethodSymbol>()
            .Where(method => roots.Contains(method.Name, StringComparer.Ordinal))
            .Select(method => method.OriginalDefinition));
        while (pending.Count > 0)
        {
            var method = pending.Pop();
            if (!reached.Add(method))
            {
                continue;
            }

            foreach (var call in calls.Where(call => SymbolEqualityComparer.Default.Equals(call.Caller, method)))
            {
                pending.Push(call.Callee);
            }
        }

        return reached;
    }

    private static string RouteProblem(
        INamedTypeSymbol endpoint,
        string feature,
        INamedTypeSymbol? featureType,
        List<(Kind Kind, INamedTypeSymbol Type, string Feature, IMethodSymbol Method, string Group, string Transaction)> registrations,
        State state)
    {
        var name = RelativeName(endpoint, feature);
        var publicLine = "\"" + name + ".Map(" + PublicGroup(registrations, feature, featureType, state) + ");\" en " + MapEndpoints + " de " + FeatureFile(feature);
        var internalLine = "\"" + name + ".Map(" + ParameterName(featureType, MapInternalEndpoints, "internalApi") + ");\" en " + MapInternalEndpoints;
        var lines = publicLine + ", o " + internalLine + " si la ruta es interna; sin esa línea la ruta no existe";
        if (!endpoint.GetMembers("Map").OfType<IMethodSymbol>().Any(ApiRouteAnalyzer.IsSliceEndpointMap))
        {
            return "no tiene un método public static void Map(IEndpointRouteBuilder grupo) y " + feature + "Feature no lo puede registrar: declaralo y agregá " + lines;
        }

        return "no está registrado en " + feature + "Feature: agregá " + lines;
    }

    private static string HandlerProblem(
        INamedTypeSymbol handler,
        string feature,
        INamedTypeSymbol? featureType,
        List<(Kind Kind, INamedTypeSymbol Type, string Feature, IMethodSymbol Method, string Group, string Transaction)> registrations,
        HashSet<IMethodSymbol> reachable,
        State state)
    {
        var services = ParameterName(featureType, AddServices, "services");
        var name = RelativeName(handler, feature);
        var where = " en " + AddServices + " de " + FeatureFile(feature) + Usings(state, feature);
        var unreadable = registrations.FirstOrDefault(registration =>
            registration.Kind == Kind.HandlerWithoutTransaction
            && Matches(registration, reachable, handler, feature));
        if (unreadable.Type is not null)
        {
            var kept = unreadable.Transaction.Length > 0 ? unreadable.Transaction : "<Clase>";
            var choice = unreadable.Transaction.Length > 0
                ? string.Empty
                : ", con la clase que ya usaba (None, Atomic o Eager)";
            return "se registra en " + feature + "Feature sin la clase de transacción escrita, y DUNE0022 y DUNE0029 la leen de esa línea: cambiala por \""
                + services + ".AddMediatorHandler<" + name + ">(MediatorTransaction." + kept + ");\"" + where + choice;
        }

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

        return "no está registrado en el mediator: agregá \"" + services + ".AddMediatorHandler<" + name + ">(MediatorTransaction." + transaction + ");\""
            + where + alternatives + "; sin esa línea Wolverine no conoce el handler y el despacho falla al correr";
    }

    private static string Usings(State state, string feature) =>
        state.MissingUsings.TryGetValue(feature, out var missing) && missing.Count > 0
            ? " (con " + string.Join(" y ", missing.Select(ns => "\"using " + ns + ";\"")) + " arriba del archivo)"
            : string.Empty;

    private static bool IsRegistered(
        List<(Kind Kind, INamedTypeSymbol Type, string Feature, IMethodSymbol Method, string Group, string Transaction)> registrations,
        HashSet<IMethodSymbol> reachable,
        Kind kind,
        INamedTypeSymbol type,
        string feature) =>
        registrations.Any(registration => registration.Kind == kind && Matches(registration, reachable, type, feature));

    private static bool Matches(
        (Kind Kind, INamedTypeSymbol Type, string Feature, IMethodSymbol Method, string Group, string Transaction) registration,
        HashSet<IMethodSymbol> reachable,
        INamedTypeSymbol type,
        string feature) =>
        registration.Feature.Equals(feature, StringComparison.Ordinal)
        && reachable.Contains(registration.Method)
        && SymbolEqualityComparer.Default.Equals(registration.Type.OriginalDefinition, type.OriginalDefinition);

    private static string PublicGroup(
        List<(Kind Kind, INamedTypeSymbol Type, string Feature, IMethodSymbol Method, string Group, string Transaction)> registrations,
        string feature,
        INamedTypeSymbol? featureType,
        State state)
    {
        var siblings = registrations
            .Where(registration => registration.Kind == Kind.Route
                && registration.Feature.Equals(feature, StringComparison.Ordinal)
                && registration.Method.Name.Equals(MapEndpoints, StringComparison.Ordinal)
                && registration.Group.Length > 0)
            .Select(registration => registration.Group)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (siblings.Count == 1)
        {
            return siblings[0];
        }

        var declared = state.Groups
            .Where(group => group.Feature.Equals(feature, StringComparison.Ordinal))
            .Select(group => group.Name)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return declared.Count == 1 ? declared[0] : ParameterName(featureType, MapEndpoints, "api");
    }

    private static string ConstantTransaction(IInvocationOperation invocation)
    {
        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter?.Type is INamedTypeSymbol { TypeKind: TypeKind.Enum, Name: TransactionType } type
                && argument.Value.ConstantValue is { HasValue: true } constant)
            {
                return type.GetMembers().OfType<IFieldSymbol>()
                    .FirstOrDefault(field => field.HasConstantValue && Equals(field.ConstantValue, constant.Value))?.Name
                    ?? string.Empty;
            }
        }

        return string.Empty;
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

    private static bool LooksGenerated(SyntaxTree tree)
    {
        var name = System.IO.Path.GetFileName(tree.FilePath);
        return name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase)
            || tree.GetRoot().GetLeadingTrivia().ToString().IndexOf("<auto-generated", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool TryEnclosingMethod(IOperation operation, out IMethodSymbol method)
    {
        method = null!;
        if (operation.SemanticModel?.GetEnclosingSymbol(operation.Syntax.SpanStart) is not IMethodSymbol enclosing
            || enclosing.MethodKind is MethodKind.AnonymousFunction or MethodKind.LocalFunction
            || enclosing.ContainingType is null)
        {
            return false;
        }

        method = enclosing;
        return true;
    }

    private static bool IsReachable(IOperation operation, System.Threading.CancellationToken cancellationToken)
    {
        var statement = operation.Syntax.FirstAncestorOrSelf<StatementSyntax>();
        if (statement is null || operation.SemanticModel is not { } model)
        {
            return true;
        }

        var flow = model.AnalyzeControlFlow(statement);
        cancellationToken.ThrowIfCancellationRequested();
        return flow is null || !flow.Succeeded || flow.StartPointIsReachable;
    }

    private sealed class State
    {
        public ConcurrentBag<(Kind Kind, INamedTypeSymbol Type, string Feature, Location Location)> Slices { get; } = new();

        public ConcurrentBag<(Kind Kind, INamedTypeSymbol Type, string Feature, IMethodSymbol Method, string Group, string Transaction)> Registrations { get; } = new();

        public ConcurrentBag<(IMethodSymbol Caller, IMethodSymbol Callee)> Calls { get; } = new();

        public ConcurrentBag<(string Feature, string Name)> Groups { get; } = new();

        public ConcurrentDictionary<string, List<string>> MissingUsings { get; } = new(StringComparer.Ordinal);
    }
}
