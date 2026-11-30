using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Dune.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OwnedResourceAccessAnalyzer : DiagnosticAnalyzer
{
    private const string OwnedResource = "TemplateApp.Shared.Domain.IOwnedResource";
    private const string TestsProject = "backend/Tests/";
    private const string CreatePermission = "Create";

    private static readonly ImmutableHashSet<string> Loads = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "Single", "SingleOrDefault", "First", "FirstOrDefault", "Last", "LastOrDefault", "Find",
        "SingleAsync", "SingleOrDefaultAsync", "FirstAsync", "FirstOrDefaultAsync", "LastAsync", "LastOrDefaultAsync", "FindAsync");

    private static readonly ImmutableHashSet<string> Inserts = ImmutableHashSet.Create(
        StringComparer.Ordinal, "Add", "AddAsync", "AddRange", "AddRangeAsync");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DuneDiagnostics.OwnedResourceAccess);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (start.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(HostBoundaryAnalyzer.ProjectPathOption, out var projectPath)
                && DunePaths.Normalize(projectPath).TrimStart('/').StartsWith(TestsProject, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var owned = start.Compilation.GetTypeByMetadataName(OwnedResource);
            if (owned is not null)
            {
                start.RegisterSymbolStartAction(symbol => AnalyzeHandler(symbol, owned), SymbolKind.NamedType);
            }
        });
    }

    private static void AnalyzeHandler(SymbolStartAnalysisContext context, INamedTypeSymbol owned)
    {
        var handler = (INamedTypeSymbol)context.Symbol;
        if (!MediatorRegistrations.IsNestedHandler(handler)
            || handler.Locations.FirstOrDefault(location => location.IsInSource) is not { } location)
        {
            return;
        }

        var path = DunePaths.Normalize(location.SourceTree?.FilePath);
        if (DunePaths.IsTestsFile(path)
            || !DunePaths.TryGetFeature(path, out var feature)
            || !DunePaths.TryGetSlice(path, out var slice)
            || Exempt(context.Compilation, handler, slice))
        {
            return;
        }

        var loads = new ConcurrentQueue<(Location Location, ITypeSymbol Type)>();
        var inserts = new ConcurrentQueue<(Location Location, ITypeSymbol Type)>();
        var checks = new ConcurrentQueue<string>();
        context.RegisterOperationAction(
            operation =>
            {
                var invocation = (IInvocationOperation)operation.Operation;
                var method = invocation.TargetMethod;
                if (IsAccessCheck(method, owned) && AsksOwnPermission(invocation, feature, name: null))
                {
                    checks.Enqueue("access");
                }
                else if (IsPermissionCheck(method) && AsksOwnPermission(invocation, feature, CreatePermission))
                {
                    checks.Enqueue("permission");
                }
                else if (LoadedType(method) is { } loaded && IsOwned(loaded, owned))
                {
                    loads.Enqueue((invocation.Syntax.GetLocation(), loaded));
                }
                else if (InsertedType(invocation, owned) is { } inserted)
                {
                    inserts.Enqueue((invocation.Syntax.GetLocation(), inserted));
                }
            },
            OperationKind.Invocation);

        context.RegisterSymbolEndAction(end =>
        {
            var permissions = feature + "Permissions";
            if (loads.TryPeek(out var load) && !checks.Contains("access"))
            {
                end.ReportDiagnostic(Diagnostic.Create(
                    DuneDiagnostics.OwnedResourceAccess,
                    load.Location,
                    handler.ContainingType.Name,
                    $"carga '{load.Type.Name}', que es un IOwnedResource, y no chequea el acceso: si no existe devolvé el 404, y después dejá pasar solo al dueño o a quien tenga el permiso con `if (!await _auth.CanAccessAsync(callerId, recurso, {permissions}.<Permiso>, ct)) return <Errores>.Forbidden;` (IAuthModule, en el monolito) o con `Caller.CanAccess(recurso, {permissions}.<Permiso>)` (en un proceso propio). El permiso es una constante de Access/{permissions}.cs"));
            }

            if (inserts.TryPeek(out var insert) && !checks.Contains("permission"))
            {
                end.ReportDiagnostic(Diagnostic.Create(
                    DuneDiagnostics.OwnedResourceAccess,
                    insert.Location,
                    handler.ContainingType.Name,
                    $"da de alta '{insert.Type.Name}', que es un IOwnedResource, y no pide el permiso Create de su feature: antes de crearlo, `if (!await _auth.HasPermissionAsync(callerId, {permissions}.Create, ct)) return <Errores>.Forbidden;` (IAuthModule, en el monolito: si su contrato todavía no tiene HasPermissionAsync, `comando <Slice> --feature {feature} --alta` de tools/Molde lo agrega, delegando en AccessPolicy) o `Caller.HasPermission({permissions}.Create)` (en un proceso propio). Otro permiso de la feature (Read, Update) no cuenta: el alta pide Create"));
            }
        });
    }

    private static bool Exempt(Compilation compilation, INamedTypeSymbol handler, string slice)
    {
        var ns = DuneSymbols.NamespaceOf(handler.ContainingType);
        var endpoint = compilation.GetTypeByMetadataName((ns.Length == 0 ? string.Empty : ns + ".") + slice + "Endpoint");
        return DuneExemptions.Exempts(endpoint, DuneExemptions.OwnedResourceAccess);
    }

    private static bool IsAccessCheck(IMethodSymbol method, INamedTypeSymbol owned) =>
        method.Name is "CanAccess" or "CanAccessAsync"
        && method.Parameters.Any(parameter => SymbolEqualityComparer.Default.Equals(parameter.Type, owned));

    private static bool IsPermissionCheck(IMethodSymbol method) =>
        method.Name is "HasPermission" or "HasPermissionAsync";

    private static bool AsksOwnPermission(IInvocationOperation invocation, string feature, string? name) =>
        invocation.Arguments.Any(argument =>
        {
            var value = argument.Value;
            while (value is IConversionOperation conversion)
            {
                value = conversion.Operand;
            }

            return value is IFieldReferenceOperation { Field: { IsConst: true } field }
                && (name is null || field.Name.Equals(name, StringComparison.Ordinal))
                && field.ContainingType.Name.Equals(feature + "Permissions", StringComparison.Ordinal)
                && DuneSymbols.NamespaceOf(field.ContainingType).EndsWith(".Features." + feature + ".Access", StringComparison.Ordinal);
        });

    private static ITypeSymbol? LoadedType(IMethodSymbol method)
    {
        if (!Loads.Contains(method.Name)
            || !(DuneSymbols.InNamespace(method.ContainingType, "Microsoft.EntityFrameworkCore") || DuneSymbols.InNamespace(method.ContainingType, "System.Linq")))
        {
            return null;
        }

        var type = method.ReturnType;
        if (type is INamedTypeSymbol { Arity: 1 } awaited
            && awaited.Name is "Task" or "ValueTask"
            && DuneSymbols.NamespaceOf(awaited).Equals("System.Threading.Tasks", StringComparison.Ordinal))
        {
            type = awaited.TypeArguments[0];
        }

        return type;
    }

    private static ITypeSymbol? InsertedType(IInvocationOperation invocation, INamedTypeSymbol owned)
    {
        var method = invocation.TargetMethod;
        if (!Inserts.Contains(method.Name))
        {
            return null;
        }

        if (method.ContainingType is { } set && DuneSymbols.IsDbSet(set))
        {
            return IsOwned(set.TypeArguments[0], owned) ? set.TypeArguments[0] : null;
        }

        if (!DuneSymbols.InNamespace(method.ContainingType, "Microsoft.EntityFrameworkCore"))
        {
            return null;
        }

        if (method.IsGenericMethod && method.TypeArguments.Length == 1)
        {
            return IsOwned(method.TypeArguments[0], owned) ? method.TypeArguments[0] : null;
        }

        return invocation.Arguments
            .SelectMany(argument => Inserted(argument.Value))
            .SelectMany(operation => EntityTypes(operation.Type))
            .FirstOrDefault(type => IsOwned(type, owned));
    }

    private static System.Collections.Generic.IEnumerable<IOperation> Inserted(IOperation? value)
    {
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }

        if (value is null)
        {
            yield break;
        }

        yield return value;
        var parts = value switch
        {
            IArrayCreationOperation array => array.Initializer?.ElementValues.AsEnumerable() ?? Enumerable.Empty<IOperation>(),
            ICollectionExpressionOperation collection => collection.Elements.Select(element => element is ISpreadOperation spread ? spread.Operand : element),
            IObjectCreationOperation { Initializer: { } initializer } => initializer.Initializers.OfType<IInvocationOperation>().SelectMany(add => add.Arguments.Select(argument => argument.Value)),
            IConditionalOperation conditional => new[] { conditional.WhenTrue, conditional.WhenFalse },
            ICoalesceOperation coalesce => new[] { coalesce.Value, coalesce.WhenNull },
            _ => Enumerable.Empty<IOperation>(),
        };

        foreach (var part in parts)
        {
            foreach (var inner in Inserted(part))
            {
                yield return inner;
            }
        }
    }

    private static System.Collections.Generic.IEnumerable<ITypeSymbol> EntityTypes(ITypeSymbol? type)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                yield return array.ElementType;
                break;
            case INamedTypeSymbol named:
                yield return named;
                foreach (var sequence in named.AllInterfaces.Prepend(named).Where(candidate => candidate.Arity == 1 && candidate.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T))
                {
                    yield return sequence.TypeArguments[0];
                }

                break;
        }
    }

    private static bool IsOwned(ITypeSymbol type, INamedTypeSymbol owned) =>
        SymbolEqualityComparer.Default.Equals(type, owned)
        || type.AllInterfaces.Contains(owned, SymbolEqualityComparer.Default);
}
