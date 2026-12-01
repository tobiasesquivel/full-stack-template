using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Dune.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OwnerErasureAnalyzer : DiagnosticAnalyzer
{
    private const string OwnedResource = "TemplateApp.Shared.Domain.IOwnedResource";
    private const string EntityConfiguration = "Microsoft.EntityFrameworkCore.IEntityTypeConfiguration`1";
    private const string Ownership = "TemplateApp.Infrastructure.Persistence.Ownership";
    private const string ErasedWithOwner = "ErasedWithOwner";
    private const string Participant = "IAccountClosureParticipant";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DuneDiagnostics.OwnerErasure, DuneDiagnostics.ClosureParticipant);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (start.Compilation.GetTypeByMetadataName(OwnedResource) is { } owned
                && start.Compilation.GetTypeByMetadataName(EntityConfiguration) is { } configuration)
            {
                start.RegisterOperationBlockAction(block => AnalyzeConfiguration(block, owned, configuration));
            }

            var erasing = new ConcurrentBag<(string Feature, Location Location, INamedTypeSymbol? FeatureType)>();
            var participating = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
            start.RegisterOperationAction(
                operation =>
                {
                    var invocation = (IInvocationOperation)operation.Operation;
                    var path = DunePaths.Normalize(invocation.Syntax.SyntaxTree.FilePath);
                    if (!InProduct(path) || !DunePaths.TryGetFeature(path, out var feature))
                    {
                        return;
                    }

                    if (IsErasedWithOwner(invocation.TargetMethod))
                    {
                        var member = DuneExemptions.TopLevelType(operation.ContainingSymbol);
                        erasing.Add((feature, invocation.Syntax.GetLocation(), member is null ? null : DuneExemptions.FeatureType(operation.Compilation, member, feature)));
                    }
                    else if (invocation.TargetMethod.TypeArguments.Any(IsParticipant))
                    {
                        participating.TryAdd(feature, 0);
                    }
                },
                OperationKind.Invocation);

            start.RegisterCompilationEndAction(end =>
            {
                foreach (var feature in erasing.GroupBy(call => call.Feature, StringComparer.Ordinal))
                {
                    if (participating.ContainsKey(feature.Key))
                    {
                        continue;
                    }

                    if (feature.Any(call => DuneExemptions.Exempts(call.FeatureType, DuneExemptions.ClosureParticipant)))
                    {
                        continue;
                    }

                    var first = feature
                        .OrderBy(call => call.Location.SourceTree!.FilePath, StringComparer.Ordinal)
                        .ThenBy(call => call.Location.SourceSpan.Start)
                        .First();

                    end.ReportDiagnostic(Diagnostic.Create(
                        DuneDiagnostics.ClosureParticipant,
                        first.Location,
                        feature.Key,
                        $"borra filas con su dueño (ErasedWithOwner) y no participa del cierre de cuenta: registrá su participante en {feature.Key}Feature (`services.AddScoped<IAccountClosureParticipant, DeleteOwned{feature.Key}.DeleteOwned{feature.Key}>();`, que genera `feature {feature.Key} --con-dueño` de tools/Molde) o, si participa de otra forma (desde otro proceso por el bus, o porque es Auth o Users, que hacen el cierre), declaralo con [DuneExemption(DuneCheck.ClosureParticipant, \"motivo\")] en {feature.Key}Feature"));
                }
            });
        });
    }

    private static void AnalyzeConfiguration(OperationBlockAnalysisContext context, INamedTypeSymbol owned, INamedTypeSymbol configuration)
    {
        if (context.OwningSymbol is not IMethodSymbol { Name: "Configure" } method
            || method.ContainingType is not { ContainingType: null } configurer
            || configurer.AllInterfaces.FirstOrDefault(i => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, configuration)) is not { } implemented
            || implemented.TypeArguments[0] is not INamedTypeSymbol entity
            || !IsOwnedEntity(entity, owned)
            || method.Locations.FirstOrDefault(location => location.IsInSource) is not { } location
            || !InProduct(DunePaths.Normalize(location.SourceTree!.FilePath)))
        {
            return;
        }

        var erased = context.OperationBlocks
            .SelectMany(block => block.DescendantsAndSelf())
            .OfType<IInvocationOperation>()
            .Any(invocation => IsErasedWithOwner(invocation.TargetMethod));
        if (erased)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DuneDiagnostics.OwnerErasure,
            location,
            configurer.Name,
            $"configura la entidad con dueño '{entity.Name}' sin declarar que sus filas se borran con su dueño: `builder.ErasedWithOwner(e => e.OwnerId);`, como la configuración que genera `feature --con-dueño`"));
    }

    private static bool IsErasedWithOwner(IMethodSymbol method) =>
        method.Name.Equals(ErasedWithOwner, StringComparison.Ordinal)
        && DuneSymbols.NamespaceOf(method.ContainingType).Equals(Ownership, StringComparison.Ordinal);

    private static bool IsParticipant(ITypeSymbol type) =>
        type is INamedTypeSymbol { TypeKind: TypeKind.Interface } named
        && named.Name.Equals(Participant, StringComparison.Ordinal)
        && DuneSymbols.NamespaceOf(named).Equals(Ownership, StringComparison.Ordinal);

    private static bool IsOwnedEntity(INamedTypeSymbol type, INamedTypeSymbol owned) =>
        type.TypeKind == TypeKind.Class
        && type.AllInterfaces.Contains(owned, SymbolEqualityComparer.Default)
        && type.Locations.Any(location =>
            location.IsInSource
            && DunePaths.Normalize(location.SourceTree!.FilePath) is var path
            && DunePaths.TryGetFeature(path, out _)
            && DunePaths.IsDomainFile(path));

    private static bool InProduct(string path) =>
        DunePaths.IsBackendFile(path) && !DunePaths.IsMigration(path) && !DunePaths.IsTestsFile(path);
}
