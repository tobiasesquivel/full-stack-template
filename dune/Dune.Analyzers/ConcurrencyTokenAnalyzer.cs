using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Dune.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ConcurrencyTokenAnalyzer : DiagnosticAnalyzer
{
    private const string OwnedResource = "TemplateApp.Shared.Domain.IOwnedResource";
    private const string EntityConfiguration = "Microsoft.EntityFrameworkCore.IEntityTypeConfiguration`1";
    private const string TimestampAttribute = "System.ComponentModel.DataAnnotations.TimestampAttribute";
    private const string VersionName = "Version";

    private static readonly ImmutableHashSet<string> RowVersions = ImmutableHashSet.Create(
        StringComparer.Ordinal, "IsRowVersion", "UseXminAsConcurrencyToken");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DuneDiagnostics.ConcurrencyToken);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            start.RegisterOperationAction(AnalyzeRowVersion, OperationKind.Invocation);
            if (start.Compilation.GetTypeByMetadataName(TimestampAttribute) is { } timestamp)
            {
                start.RegisterSymbolAction(symbol => AnalyzeTimestamp(symbol, timestamp), SymbolKind.Property);
            }

            if (start.Compilation.GetTypeByMetadataName(OwnedResource) is { } owned
                && start.Compilation.GetTypeByMetadataName(EntityConfiguration) is { } configuration)
            {
                start.RegisterOperationBlockAction(block => AnalyzeConfiguration(block, owned, configuration));
            }
        });
    }

    private static void AnalyzeConfiguration(OperationBlockAnalysisContext context, INamedTypeSymbol owned, INamedTypeSymbol configuration)
    {
        if (context.OwningSymbol is not IMethodSymbol { Name: "Configure" } method
            || method.ContainingType is not { ContainingType: null } configurer
            || configurer.AllInterfaces.FirstOrDefault(i => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, configuration)) is not { } implemented
            || implemented.TypeArguments[0] is not INamedTypeSymbol entity
            || !IsOwnedEntity(entity, owned)
            || !InProduct(method.Locations.FirstOrDefault(location => location.IsInSource))
            || DuneExemptions.Exempts(configurer, DuneExemptions.ConcurrencyToken))
        {
            return;
        }

        var version = context.OperationBlocks
            .SelectMany(block => block.DescendantsAndSelf())
            .OfType<IInvocationOperation>()
            .Select(invocation => (Invocation: invocation, Property: VersionMarkedBy(invocation)))
            .Where(mark => mark.Property is not null)
            .OrderBy(mark => mark.Invocation.Syntax.Span.End)
            .LastOrDefault() is { Property: { } marked } last && TurnsTheTokenOn(last.Invocation)
                ? marked
                : null;
        var problem = version switch
        {
            null => $"configura la entidad con dueño '{entity.Name}' sin marcar su versión: `builder.Property(e => e.Version).IsConcurrencyToken();`",
            _ when !IsDomainVersion(version) => $"marca '{entity.Name}.Version' como token de concurrencia, pero la versión del dominio es `public int Version {{ get; private set; }}`, que Create pone en 1 y cada transición sube",
            _ => null,
        };
        if (problem is null)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DuneDiagnostics.ConcurrencyToken,
            method.Locations.First(location => location.IsInSource),
            configurer.Name,
            problem));
    }

    private static void AnalyzeRowVersion(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;
        if (!RowVersions.Contains(method.Name)
            || !DuneSymbols.InNamespace(method.ContainingType, "Microsoft.EntityFrameworkCore")
            || !InProduct(invocation.Syntax.GetLocation()))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DuneDiagnostics.ConcurrencyToken,
            invocation.Syntax.GetLocation(),
            method.Name,
            "usa xmin, que la base asigna al guardar: en un comando Atomic del monolito Wolverine guarda después del handler y la respuesta sale con la versión vieja; usá la versión del dominio con IsConcurrencyToken()"));
    }

    private static void AnalyzeTimestamp(SymbolAnalysisContext context, INamedTypeSymbol timestamp)
    {
        var property = (IPropertySymbol)context.Symbol;
        var location = property.Locations.FirstOrDefault(candidate => candidate.IsInSource);
        if (!InProduct(location)
            || !property.GetAttributes().Any(attribute => SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, timestamp)))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            DuneDiagnostics.ConcurrencyToken,
            location,
            property.Name,
            "lleva [Timestamp], que la base asigna al guardar: en un comando Atomic del monolito la respuesta sale con la versión vieja; usá la versión del dominio con IsConcurrencyToken()"));
    }

    private static IPropertySymbol? VersionMarkedBy(IInvocationOperation invocation)
    {
        if (!invocation.TargetMethod.Name.Equals("IsConcurrencyToken", StringComparison.Ordinal))
        {
            return null;
        }

        var receiver = Receiver(invocation);
        while (receiver is IInvocationOperation call && !call.TargetMethod.Name.Equals("Property", StringComparison.Ordinal))
        {
            receiver = Receiver(call);
        }

        return receiver is IInvocationOperation { Arguments.Length: 1 } property
            ? property.Arguments[0].Value
                .DescendantsAndSelf()
                .OfType<IPropertyReferenceOperation>()
                .Select(reference => reference.Property)
                .FirstOrDefault(candidate => candidate.Name.Equals(VersionName, StringComparison.Ordinal))
            : null;
    }

    private static IOperation? Receiver(IInvocationOperation call) =>
        call.Instance
        ?? (call.TargetMethod.IsExtensionMethod && call.Arguments.Length > 0
            ? call.Arguments[0].Value is IConversionOperation conversion ? conversion.Operand : call.Arguments[0].Value
            : null);

    private static bool TurnsTheTokenOn(IInvocationOperation invocation) =>
        invocation.Arguments.All(argument => argument.Value.ConstantValue is { HasValue: true, Value: true });

    private static bool IsDomainVersion(IPropertySymbol version) =>
        version.Type.SpecialType == SpecialType.System_Int32
        && !version.IsStatic
        && version.SetMethod is { IsInitOnly: false, DeclaredAccessibility: Accessibility.Private };

    private static bool IsOwnedEntity(INamedTypeSymbol type, INamedTypeSymbol owned) =>
        type.TypeKind == TypeKind.Class
        && type.AllInterfaces.Contains(owned, SymbolEqualityComparer.Default)
        && type.Locations.Any(location =>
            location.IsInSource
            && DunePaths.Normalize(location.SourceTree!.FilePath) is var path
            && DunePaths.TryGetFeature(path, out _)
            && DunePaths.IsDomainFile(path));

    private static bool InProduct(Location? location)
    {
        if (location is not { IsInSource: true })
        {
            return false;
        }

        var path = DunePaths.Normalize(location.SourceTree!.FilePath);
        return DunePaths.IsBackendFile(path) && !DunePaths.IsMigration(path) && !DunePaths.IsTestsFile(path);
    }
}
