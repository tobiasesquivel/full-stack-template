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
    private const string FeatureInterface = "TemplateApp.Infrastructure.Hosting.IFeature";
    private const string AddServices = "AddServices";
    private const string MapEndpoints = "MapEndpoints";
    private const string MapInternalEndpoints = "MapInternalEndpoints";
    private const string MessagingNamespace = "TemplateApp.Infrastructure.Messaging";
    private const string TransactionType = "MediatorTransaction";

    private enum Kind
    {
        Route,
        Handler,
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

            var state = new State(start.Compilation.GetTypeByMetadataName(FeatureInterface));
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
        if (!IsFeatureFile(path, out var feature))
        {
            return;
        }

        var target = invocation.TargetMethod;
        var runs = !context.IsGeneratedCode && !IsConditional(target);
        if (ApiRouteAnalyzer.IsSliceEndpointMap(target))
        {
            IMethodSymbol? method = null;
            var accepted = runs
                && TryRegistrationLine(invocation, state, context.CancellationToken, out method)
                && (ImplementsFeature(method!, MapEndpoints, state) || ImplementsFeature(method!, MapInternalEndpoints, state));
            var group = accepted && ImplementsFeature(method!, MapEndpoints, state)
                ? GroupText(invocation.Arguments.FirstOrDefault()?.Value)
                : string.Empty;
            state.Registrations.Add((Kind.Route, target.ContainingType!, feature, accepted, group, string.Empty, false));
            return;
        }

        if (!MediatorRegistrations.TryReadHandler(invocation, out var handler))
        {
            return;
        }

        var written = runs
            && TryRegistrationLine(invocation, state, context.CancellationToken, out var services)
            && ImplementsFeature(services!, AddServices, state)
            && Unwrap(invocation.Arguments.FirstOrDefault(argument => argument.Parameter?.Ordinal == 0)?.Value) is IParameterReferenceOperation parameter
            && SymbolEqualityComparer.Default.Equals(parameter.Parameter, services!.Parameters.FirstOrDefault());
        var readable = MediatorRegistrations.TryRead(invocation, out _, out var transaction);
        state.Registrations.Add((
            Kind.Handler,
            handler,
            feature,
            written && readable,
            string.Empty,
            readable ? transaction : ConstantTransaction(invocation),
            written && !readable));
    }

    private static bool TryRegistrationLine(
        IOperation operation,
        State state,
        System.Threading.CancellationToken cancellationToken,
        out IMethodSymbol? method)
    {
        method = null;
        if (LooksGenerated(operation.Syntax.SyntaxTree)
            || state.FeatureInterface is null
            || operation.SemanticModel is not { } model
            || model.GetEnclosingSymbol(operation.Syntax.SpanStart, cancellationToken) is not IMethodSymbol enclosing)
        {
            return false;
        }

        switch (operation.Syntax.Parent)
        {
            case ArrowExpressionClauseSyntax { Parent: BaseMethodDeclarationSyntax }:
                method = enclosing;
                return true;
            case ExpressionStatementSyntax { Parent: BlockSyntax { Parent: BaseMethodDeclarationSyntax } } statement:
                var flow = model.AnalyzeControlFlow(statement);
                method = enclosing;
                return flow is null || !flow.Succeeded || flow.StartPointIsReachable;
            default:
                return false;
        }
    }

    private static IMethodSymbol? Implementation(INamedTypeSymbol? featureType, string member, State state) =>
        featureType is not null
        && state.FeatureInterface?.GetMembers(member).OfType<IMethodSymbol>().FirstOrDefault() is { } contract
        && featureType.FindImplementationForInterfaceMember(contract) is IMethodSymbol implementation
        && SymbolEqualityComparer.Default.Equals(implementation.ContainingType, featureType)
            ? implementation
            : null;

    private static bool IsConditional(IMethodSymbol method) =>
        method.GetAttributes().Any(attribute => attribute.AttributeClass is { Name: "ConditionalAttribute" } conditional
            && DuneSymbols.NamespaceOf(conditional).Equals("System.Diagnostics", StringComparison.Ordinal));

    private static bool TakesRouteGroup(IMethodSymbol map) =>
        map.Parameters.Length == 1
        && map.Parameters[0].Type is INamedTypeSymbol { Name: "IEndpointRouteBuilder" or "RouteGroupBuilder" } group
        && DuneSymbols.NamespaceOf(group).Equals("Microsoft.AspNetCore.Routing", StringComparison.Ordinal)
        && !IsConditional(map);

    private static bool ImplementsFeature(IMethodSymbol method, string member, State state) =>
        state.FeatureInterface?.GetMembers(member).OfType<IMethodSymbol>().FirstOrDefault() is { } contract
        && SymbolEqualityComparer.Default.Equals(method.ContainingType?.FindImplementationForInterfaceMember(contract), method);

    private static string GroupText(IOperation? argument) =>
        Unwrap(argument) is { } value and (ILocalReferenceOperation or IParameterReferenceOperation) ? value.Syntax.ToString() : string.Empty;

    private static IOperation? Unwrap(IOperation? operation)
    {
        while (operation is IConversionOperation conversion)
        {
            operation = conversion.Operand;
        }

        return operation;
    }

    private static void CollectGroup(OperationAnalysisContext context, State state)
    {
        var declarator = (IVariableDeclaratorOperation)context.Operation;
        var path = DunePaths.Normalize(declarator.Syntax.SyntaxTree.FilePath);
        if (IsFeatureFile(path, out var feature)
            && declarator.Symbol.Type is INamedTypeSymbol { Name: "RouteGroupBuilder" }
            && declarator.Syntax.FirstAncestorOrSelf<LocalDeclarationStatementSyntax>() is { Parent: BlockSyntax { Parent: BaseMethodDeclarationSyntax } }
            && declarator.SemanticModel?.GetEnclosingSymbol(declarator.Syntax.SpanStart, context.CancellationToken) is IMethodSymbol method
            && ImplementsFeature(method, MapEndpoints, state))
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
            if (model.GetDeclaredSymbol(declaration, context.CancellationToken) is not IMethodSymbol { Parameters.Length: 1 } method
                || !ImplementsFeature(method, AddServices, state))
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
        foreach (var slice in state.Slices)
        {
            var mine = registrations
                .Where(registration => registration.Kind == slice.Kind
                    && registration.Feature.Equals(slice.Feature, StringComparison.Ordinal)
                    && SymbolEqualityComparer.Default.Equals(registration.Type.OriginalDefinition, slice.Type.OriginalDefinition))
                .ToList();
            if (mine.Any(registration => registration.Accepted))
            {
                continue;
            }

            var feature = DuneExemptions.FeatureType(context.Compilation, slice.Type, slice.Feature);
            var problem = slice.Kind == Kind.Route
                ? RouteProblem(context.Compilation, slice.Type, slice.Feature, feature, registrations, mine.Count > 0, state)
                : HandlerProblem(slice.Type, slice.Feature, feature, mine, state);
            var subject = slice.Kind == Kind.Route ? slice.Type.Name : slice.Type.ContainingType!.Name + "." + slice.Type.Name;
            var extra = feature?.Locations
                .Where(location => location.SourceTree is { } tree && context.Compilation.ContainsSyntaxTree(tree))
                .Take(1)
                ?? Enumerable.Empty<Location>();
            context.ReportDiagnostic(Diagnostic.Create(DuneDiagnostics.SliceRegistration, slice.Location, extra, subject, problem));
        }
    }

    private static string RouteProblem(
        Compilation compilation,
        INamedTypeSymbol endpoint,
        string feature,
        INamedTypeSymbol? featureType,
        List<(Kind Kind, INamedTypeSymbol Type, string Feature, bool Accepted, string Group, string Transaction, bool WithoutTransaction)> registrations,
        bool writtenElsewhere,
        State state)
    {
        var name = RelativeName(endpoint, feature);
        var publicLine = "\"" + name + ".Map(" + PublicGroup(registrations, feature, featureType, state) + ");\" como línea suelta del cuerpo de " + MapEndpoints + " de " + FeatureFile(feature);
        var internalImplementation = Implementation(featureType, MapInternalEndpoints, state);
        var internalLine = "\"" + name + ".Map(" + (internalImplementation?.Parameters.FirstOrDefault()?.Name ?? "internalApi") + ");\" en " + MapInternalEndpoints
            + (internalImplementation is null ? " (declarando public void MapInternalEndpoints(RouteGroupBuilder internalApi) en " + feature + "Feature)" : string.Empty);
        var lines = publicLine + ", o " + internalLine + " si la ruta es interna; sin esa línea la ruta no existe";
        var callable = endpoint.GetMembers("Map").OfType<IMethodSymbol>().Any(map =>
            ApiRouteAnalyzer.IsSliceEndpointMap(map)
            && TakesRouteGroup(map)
            && (featureType is null
                ? map.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal
                : compilation.IsSymbolAccessibleWithin(map, featureType)));
        if (!callable)
        {
            return "no tiene un método static void Map(IEndpointRouteBuilder grupo) que " + feature + "Feature pueda llamar (public o internal, sin [Conditional]): declaralo y agregá " + lines;
        }

        return writtenElsewhere
            ? "se registra en " + feature + "Feature fuera de una línea suelta de " + MapEndpoints + " o " + MapInternalEndpoints + " (en un ayudante, dentro de un bloque o donde no corre), y el host solo corre esos métodos: movelo a " + lines
            : "no está registrado en " + feature + "Feature: agregá " + lines;
    }

    private static string HandlerProblem(
        INamedTypeSymbol handler,
        string feature,
        INamedTypeSymbol? featureType,
        List<(Kind Kind, INamedTypeSymbol Type, string Feature, bool Accepted, string Group, string Transaction, bool WithoutTransaction)> mine,
        State state)
    {
        var services = Implementation(featureType, AddServices, state)?.Parameters.FirstOrDefault()?.Name ?? "services";
        var name = RelativeName(handler, feature);
        var unreadable = mine.FirstOrDefault(registration => registration.WithoutTransaction);
        if (unreadable.Type is not null)
        {
            var kept = unreadable.Transaction.Length > 0 ? unreadable.Transaction : "<Clase>";
            var choice = unreadable.Transaction.Length > 0 ? string.Empty : ", con la clase que ya usaba (None, Atomic o Eager)";
            return "se registra en " + feature + "Feature sin la clase de transacción escrita, y DUNE0022 y DUNE0029 la leen de esa línea: reemplazá esa línea de " + AddServices + " por \""
                + services + ".AddMediatorHandler<" + name + ">(MediatorTransaction." + kept + ");\"" + choice + Usings(state, feature);
        }

        string transaction;
        var alternatives = string.Empty;
        var known = mine.Select(registration => registration.Transaction).FirstOrDefault(value => value.Length > 0);
        if (known is not null)
        {
            transaction = known;
        }
        else if (handler.ContainingType!.Name.EndsWith("Query", StringComparison.Ordinal))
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

        var line = "\"" + services + ".AddMediatorHandler<" + name + ">(MediatorTransaction." + transaction + ");\" como línea suelta del cuerpo de "
            + AddServices + " de " + FeatureFile(feature) + Usings(state, feature) + alternatives;
        return mine.Count > 0
            ? "se registra en " + feature + "Feature fuera de una línea suelta de " + AddServices + " sobre su parámetro (en un ayudante, dentro de un bloque, en otra colección o donde no corre), y el host solo corre AddServices: movelo a " + line
            : "no está registrado en el mediator: agregá " + line + "; sin esa línea Wolverine no conoce el handler y el despacho falla al correr";
    }

    private static string Usings(State state, string feature) =>
        state.MissingUsings.TryGetValue(feature, out var missing) && missing.Count > 0
            ? " (con " + string.Join(" y ", missing.Select(ns => "\"using " + ns + ";\"")) + " arriba del archivo)"
            : string.Empty;

    private static string PublicGroup(
        List<(Kind Kind, INamedTypeSymbol Type, string Feature, bool Accepted, string Group, string Transaction, bool WithoutTransaction)> registrations,
        string feature,
        INamedTypeSymbol? featureType,
        State state)
    {
        var siblings = registrations
            .Where(registration => registration.Kind == Kind.Route
                && registration.Feature.Equals(feature, StringComparison.Ordinal)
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
        return declared.Count == 1 ? declared[0] : Implementation(featureType, MapEndpoints, state)?.Parameters.FirstOrDefault()?.Name ?? "api";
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

    private sealed class State
    {
        public State(INamedTypeSymbol? featureInterface) => FeatureInterface = featureInterface;

        public INamedTypeSymbol? FeatureInterface { get; }

        public ConcurrentBag<(Kind Kind, INamedTypeSymbol Type, string Feature, Location Location)> Slices { get; } = new();

        public ConcurrentBag<(Kind Kind, INamedTypeSymbol Type, string Feature, bool Accepted, string Group, string Transaction, bool WithoutTransaction)> Registrations { get; } = new();

        public ConcurrentBag<(string Feature, string Name)> Groups { get; } = new();

        public ConcurrentDictionary<string, List<string>> MissingUsings { get; } = new(StringComparer.Ordinal);
    }
}
