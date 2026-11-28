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
        var target = invocation.TargetMethod;
        var isRoute = IsRegistrationMap(target);
        INamedTypeSymbol? handler = null;
        if ((!isRoute && !MediatorRegistrations.TryReadHandler(invocation, out handler))
            || !TryFeatureOf(isRoute ? target.ContainingType : handler!, out var feature))
        {
            return;
        }

        var ownFile = IsFeatureFile(path, out var fileFeature) && fileFeature.Equals(feature, StringComparison.Ordinal);
        var runs = ownFile && !context.IsGeneratedCode && !IsConditional(target);
        if (isRoute)
        {
            IMethodSymbol? method = null;
            var accepted = runs
                && TryRegistrationLine(invocation, state, context.CancellationToken, out method)
                && (ImplementsFeature(method!, MapEndpoints, state) || ImplementsFeature(method!, MapInternalEndpoints, state));
            var group = GroupText(invocation.Arguments.FirstOrDefault()?.Value);
            if (accepted)
            {
                var member = ImplementsFeature(method!, MapEndpoints, state) ? MapEndpoints : MapInternalEndpoints;
                if (group.Length > 0)
                {
                    state.RouteGroups.Add((feature, member, group));
                }
                else
                {
                    state.InlineGroups.Add((feature, member));
                }
            }
            else if (group.Length > 0
                && Unwrap(invocation.Arguments.FirstOrDefault()?.Value) is ILocalReferenceOperation local
                && local.Local.Type is INamedTypeSymbol { Name: "RouteGroupBuilder" }
                && OuterMethod(invocation, context.CancellationToken) is { } outer
                && SymbolEqualityComparer.Default.Equals(local.Local.ContainingSymbol, outer)
                && (ImplementsFeature(outer, MapEndpoints, state) || ImplementsFeature(outer, MapInternalEndpoints, state)))
            {
                var member = ImplementsFeature(outer, MapInternalEndpoints, state) ? MapInternalEndpoints : MapEndpoints;
                state.MisplacedGroups.Add((feature, target.ContainingType!, member, group));
            }
            else if (!accepted
                && Unwrap(invocation.Arguments.FirstOrDefault()?.Value) is { } expression
                && expression is not (ILocalReferenceOperation or IParameterReferenceOperation)
                && expression.Type is INamedTypeSymbol { Name: "RouteGroupBuilder" }
                && OuterMethod(invocation, context.CancellationToken) is { } owner
                && (ImplementsFeature(owner, MapEndpoints, state) || ImplementsFeature(owner, MapInternalEndpoints, state)))
            {
                var member = ImplementsFeature(owner, MapInternalEndpoints, state) ? MapInternalEndpoints : MapEndpoints;
                var inner = expression.DescendantsAndSelf()
                    .OfType<ILocalReferenceOperation>()
                    .Select(reference => reference.Local)
                    .Where(local => local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax().FirstAncestorOrSelf<LocalDeclarationStatementSyntax>() is not { Parent: BlockSyntax { Parent: BaseMethodDeclarationSyntax } })
                    .Select(WrittenVariableName)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(name => name, StringComparer.Ordinal);
                state.MisplacedExpressions.Add((feature, target.ContainingType!, member, expression.Syntax.ToString(), string.Join(", ", inner)));
            }

            var placedButConditional = !accepted
                && ownFile
                && !context.IsGeneratedCode
                && IsConditional(target)
                && TryRegistrationLine(invocation, state, context.CancellationToken, out var placed)
                && (ImplementsFeature(placed!, MapEndpoints, state) || ImplementsFeature(placed!, MapInternalEndpoints, state));
            state.Registrations.Add((Kind.Route, target.ContainingType!, feature, accepted, string.Empty, string.Empty, placedButConditional));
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
            handler!,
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
        if (state.FeatureInterface is null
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

    private static IMethodSymbol? OuterMethod(IOperation operation, System.Threading.CancellationToken cancellationToken)
    {
        var symbol = operation.SemanticModel?.GetEnclosingSymbol(operation.Syntax.SpanStart, cancellationToken);
        while (symbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction })
        {
            symbol = symbol.ContainingSymbol;
        }

        return symbol as IMethodSymbol;
    }

    private static string WrittenName(IParameterSymbol? parameter, string fallback) =>
        parameter?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is ParameterSyntax syntax
            ? syntax.Identifier.Text
            : parameter?.Name ?? fallback;

    private static bool TryFeatureOf(INamedTypeSymbol? type, out string feature)
    {
        feature = string.Empty;
        return type?.Locations.FirstOrDefault(location => location.IsInSource) is { } location
            && DunePaths.TryGetFeature(DunePaths.Normalize(location.SourceTree?.FilePath), out feature);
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

    private static bool IsRouteGroupType(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "IEndpointRouteBuilder" or "RouteGroupBuilder" } group
        && DuneSymbols.NamespaceOf(group).Equals("Microsoft.AspNetCore.Routing", StringComparison.Ordinal);

    private static string WrittenVariableName(ISymbol symbol) =>
        symbol.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() switch
        {
            VariableDeclaratorSyntax declarator => declarator.Identifier.Text,
            SingleVariableDesignationSyntax designation => designation.Identifier.Text,
            ParameterSyntax parameter => parameter.Identifier.Text,
            _ => symbol.Name,
        };

    private static bool IsRegistrationMap(IMethodSymbol map) =>
        map.IsStatic
        && map.Name.Equals("Map", StringComparison.Ordinal)
        && map.ContainingType is { } endpoint
        && endpoint.Name.EndsWith("Endpoint", StringComparison.Ordinal)
        && DuneSymbols.InNamespace(endpoint, "TemplateApp.Features")
        && map.Parameters.Length >= 1
        && IsRouteGroupType(map.Parameters[0].Type)
        && map.Parameters.Skip(1).All(parameter => parameter.IsOptional || parameter.IsParams);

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
            if (model.GetDeclaredSymbol(declaration, context.CancellationToken) is not IMethodSymbol { Parameters.Length: 1 } method)
            {
                continue;
            }

            foreach (var member in new[] { MapEndpoints, MapInternalEndpoints })
            {
                if (ImplementsFeature(method, member, state) && declaration.Body is { Statements.Count: > 0 } body)
                {
                    foreach (var symbol in model.LookupSymbols(body.Statements[0].SpanStart))
                    {
                        var type = symbol switch
                        {
                            ILocalSymbol local => local.Type,
                            _ => null,
                        };
                        if (IsRouteGroupType(type) && WrittenVariableName(symbol) is { Length: > 0 } name)
                        {
                            if (type!.Name.Equals("RouteGroupBuilder", StringComparison.Ordinal))
                            {
                                state.Groups.Add((feature, member, name));
                            }
                            else
                            {
                                state.InterfaceGroups.Add((feature, member, name));
                            }
                        }
                    }
                }
            }

            if (!ImplementsFeature(method, AddServices, state))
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
                ? RouteProblem(context.Compilation, slice.Type, slice.Feature, feature, mine.Count > 0, mine.Any(registration => registration.WithoutTransaction), state)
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
        bool writtenElsewhere,
        bool placedButConditional,
        State state)
    {
        var name = RelativeName(endpoint, feature, featureType);
        var publicLine = "\"" + name + ".Map(" + Group(endpoint, feature, featureType, MapEndpoints, "api", state, out var publicChoice) + ");\" como línea suelta del cuerpo de " + MapEndpoints + " de " + FeatureFile(feature) + publicChoice;
        var internalImplementation = Implementation(featureType, MapInternalEndpoints, state);
        var internalLine = "\"" + name + ".Map(" + Group(endpoint, feature, featureType, MapInternalEndpoints, "internalApi", state, out var internalChoice) + ");\" en " + MapInternalEndpoints
            + (internalImplementation is null ? " (declarando public void MapInternalEndpoints(RouteGroupBuilder internalApi) en " + feature + "Feature)" : internalChoice);
        var lines = "la línea que corresponde (Dune no sabe si la ruta es pública o interna): si es pública, " + publicLine + "; si es interna, " + internalLine + "; sin esa línea la ruta no existe";
        var maps = endpoint.GetMembers("Map").OfType<IMethodSymbol>()
            .Where(IsRegistrationMap)
            .ToList();
        bool Callable(IMethodSymbol map) =>
            featureType is null
                ? map.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal
                : compilation.IsSymbolAccessibleWithin(map, featureType);
        if (maps.Count == 0)
        {
            return "no tiene un método static void Map(IEndpointRouteBuilder grupo) y " + feature + "Feature no lo puede registrar: declaralo y agregá " + lines;
        }

        if (maps.Where(map => Callable(map) && !IsConditional(map))
            .GroupBy(map => map.Parameters[0].Type, SymbolEqualityComparer.Default)
            .Any(same => same.Count() > 1 && !same.Any(map => map.Parameters.Length == 1)))
        {
            return "tiene más de un Map que se puede llamar solo con el grupo, y C# no puede elegir entre ellos: dejá uno solo y agregá " + lines;
        }

        if (!maps.Any(map => Callable(map) && !IsConditional(map)))
        {
            if (!maps.Any(Callable))
            {
                return "tiene su Map(IEndpointRouteBuilder) inaccesible desde " + feature + "Feature: hacelo public o internal y agregá " + lines;
            }

            return placedButConditional
                ? "tiene su Map(IEndpointRouteBuilder) marcado con [Conditional], y según cómo se compile el compilador puede omitir la llamada: sacale el atributo; su registro en " + feature + "Feature ya está en su lugar"
                : writtenElsewhere
                    ? "tiene su Map(IEndpointRouteBuilder) marcado con [Conditional], y según cómo se compile el compilador puede omitir la llamada: sacale el atributo y mové su registro a " + lines
                    : "tiene su Map(IEndpointRouteBuilder) marcado con [Conditional], y según cómo se compile el compilador puede omitir la llamada: sacale el atributo y agregá " + lines;
        }

        return writtenElsewhere
            ? "se registra fuera de una línea suelta de " + MapEndpoints + " o " + MapInternalEndpoints + " de " + FeatureFile(feature) + " (en otro archivo, un ayudante, un bloque o donde no corre), y el host solo corre esos métodos: movelo a " + lines
            : "no está registrado en " + feature + "Feature: agregá " + lines;
    }

    private static string HandlerProblem(
        INamedTypeSymbol handler,
        string feature,
        INamedTypeSymbol? featureType,
        List<(Kind Kind, INamedTypeSymbol Type, string Feature, bool Accepted, string Group, string Transaction, bool WithoutTransaction)> mine,
        State state)
    {
        var services = WrittenName(Implementation(featureType, AddServices, state)?.Parameters.FirstOrDefault(), "services");
        var name = RelativeName(handler, feature, featureType);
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
        else if (mine.Count > 0)
        {
            transaction = "<Clase>";
            alternatives = ", con la clase que ya usaba (None, Atomic o Eager), que Dune no puede leer de esa llamada";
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
            transaction = "<Clase>";
            alternatives = "; Dune no puede deducir la clase de un comando, elegila: Atomic si el comando es todo o nada, Eager si el handler necesita la transacción de EF del outbox de Wolverine (arranca una saga), o None si una escritura tiene que quedar aunque responda un error";
        }

        var line = "\"" + services + ".AddMediatorHandler<" + name + ">(MediatorTransaction." + transaction + ");\" como línea suelta del cuerpo de "
            + AddServices + " de " + FeatureFile(feature) + Usings(state, feature) + alternatives;
        return mine.Count > 0
            ? "se registra fuera de una línea suelta de " + AddServices + " de " + FeatureFile(feature) + " sobre su parámetro (en otro archivo, un ayudante, un bloque, otra colección o donde no corre), y el host solo corre AddServices: movelo a " + line
            : "no está registrado en el mediator: agregá " + line + "; sin esa línea Wolverine no conoce el handler y el despacho falla al correr";
    }

    private static string Usings(State state, string feature) =>
        state.MissingUsings.TryGetValue(feature, out var missing) && missing.Count > 0
            ? " (con " + string.Join(" y ", missing.Select(ns => "\"using " + ns + ";\"")) + " arriba del archivo)"
            : string.Empty;

    private static string Group(INamedTypeSymbol endpoint, string feature, INamedTypeSymbol? featureType, string member, string fallback, State state, out string choice)
    {
        choice = string.Empty;
        bool Here((string Feature, string Member, string Name) group) =>
            group.Feature.Equals(feature, StringComparison.Ordinal) && group.Member.Equals(member, StringComparison.Ordinal);
        var original = state.MisplacedGroups
            .Where(group => group.Feature.Equals(feature, StringComparison.Ordinal)
                && group.Member.Equals(member, StringComparison.Ordinal)
                && SymbolEqualityComparer.Default.Equals(group.Endpoint.OriginalDefinition, endpoint.OriginalDefinition))
            .Select(group => group.Name)
            .FirstOrDefault();
        var used = state.RouteGroups.Where(Here)
            .GroupBy(group => group.Name, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => group.Key)
            .ToList();
        var declared = state.Groups.Where(Here).Select(group => group.Name).OrderBy(name => name, StringComparer.Ordinal).ToList();
        var parameter = Implementation(featureType, member, state)?.Parameters.FirstOrDefault();
        var baseGroup = WrittenName(parameter, fallback);
        var others = used.Concat(declared).Distinct(StringComparer.Ordinal).ToList();
        var expression = state.MisplacedExpressions
            .Where(group => group.Feature.Equals(feature, StringComparison.Ordinal)
                && group.Member.Equals(member, StringComparison.Ordinal)
                && SymbolEqualityComparer.Default.Equals(group.Endpoint.OriginalDefinition, endpoint.OriginalDefinition))
            .Select(group => (group.Expression, group.Inner))
            .FirstOrDefault();
        if (original is null && expression.Expression is not null)
        {
            var moves = expression.Inner.Length > 0
                ? "; antes, sacá también del bloque la declaración de " + expression.Inner + ", que esa expresión usa"
                : string.Empty;
            choice = " (con el grupo que ya usa: declaralo antes en una línea suelta, \"RouteGroupBuilder grupo = " + expression.Expression + ";\"" + moves + ")";
            return "grupo";
        }

        if (original is not null)
        {
            choice = " (con el grupo que ya usa, " + original + "; si está declarado dentro de un bloque, sacá su declaración a una línea suelta antes de esta)";
            return original;
        }

        if (others.Count == 0 && state.InlineGroups.Any(group => group.Feature.Equals(feature, StringComparison.Ordinal) && group.Member.Equals(member, StringComparison.Ordinal)))
        {
            choice = " (las otras rutas de " + member + " arman su grupo dentro de Map: declará en una línea suelta el grupo que le toca a esta ruta, RouteGroupBuilder grupo = ...;)";
            return "grupo";
        }

        var candidates = others.Concat(new[] { baseGroup }).Distinct(StringComparer.Ordinal).ToList();
        if (candidates.Count > 1)
        {
            choice = " (elegí el grupo según el prefijo que le toca a esta ruta: " + string.Join(", ", candidates.Take(candidates.Count - 1)) + " o " + candidates[candidates.Count - 1] + ")";
        }

        var interfaces = state.InterfaceGroups.Where(Here).Select(group => group.Name).Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToList();
        if (interfaces.Count > 0)
        {
            choice += " (" + string.Join(", ", interfaces) + " está declarado como IEndpointRouteBuilder, que DUNE0011 no acepta en un Map de slice: si es el grupo de esta ruta, declaralo como RouteGroupBuilder y pasalo)";
        }

        return others.Count > 0 ? others[0] : baseGroup;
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

    private static string RelativeName(INamedTypeSymbol type, string feature, INamedTypeSymbol? featureType)
    {
        var full = type.ToDisplayString();
        var marker = ".Features." + feature + ".";
        var index = full.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            return full;
        }

        var relative = full.Substring(index + marker.Length);
        var first = relative.Split('.')[0];
        for (var current = featureType; current is not null; current = current.BaseType)
        {
            if (current.GetMembers(first).Length > 0)
            {
                return "global::" + full;
            }
        }

        return relative;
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
            || tree.GetRoot().GetLeadingTrivia()
                .Where(trivia => trivia.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.MultiLineCommentTrivia))
                .Any(trivia => trivia.ToString().IndexOf("<auto-generated", StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private sealed class State
    {
        public State(INamedTypeSymbol? featureInterface) => FeatureInterface = featureInterface;

        public INamedTypeSymbol? FeatureInterface { get; }

        public ConcurrentBag<(Kind Kind, INamedTypeSymbol Type, string Feature, Location Location)> Slices { get; } = new();

        public ConcurrentBag<(Kind Kind, INamedTypeSymbol Type, string Feature, bool Accepted, string Group, string Transaction, bool WithoutTransaction)> Registrations { get; } = new();

        public ConcurrentBag<(string Feature, string Member, string Name)> Groups { get; } = new();

        public ConcurrentBag<(string Feature, string Member, string Name)> RouteGroups { get; } = new();

        public ConcurrentBag<(string Feature, INamedTypeSymbol Endpoint, string Member, string Name)> MisplacedGroups { get; } = new();

        public ConcurrentBag<(string Feature, string Member)> InlineGroups { get; } = new();

        public ConcurrentBag<(string Feature, string Member, string Name)> InterfaceGroups { get; } = new();

        public ConcurrentBag<(string Feature, INamedTypeSymbol Endpoint, string Member, string Expression, string Inner)> MisplacedExpressions { get; } = new();

        public ConcurrentDictionary<string, List<string>> MissingUsings { get; } = new(StringComparer.Ordinal);
    }
}
