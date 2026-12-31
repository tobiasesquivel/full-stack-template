using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Dune.Analyzers;

internal static class DuneExemptions
{
    public const string AttributeName = "DuneExemptionAttribute";
    public const string AttributeNamespace = "TemplateApp.Shared.Architecture";

    public const string IdempotentPost = "IdempotentPost";
    public const string ReadSliceLoadsEntity = "ReadSliceLoadsEntity";
    public const string MediatorEndpoint = "MediatorEndpoint";
    public const string TransactionOwner = "TransactionOwner";
    public const string OwnedResourceAccess = "OwnedResourceAccess";
    public const string ConcurrencyToken = "ConcurrencyToken";
    public const string ClosureParticipant = "ClosureParticipant";
    public const string MigrationTypeChange = "MigrationTypeChange";

    private const int MigrationIdPrefixLength = 15;

    public static bool Exempts(INamedTypeSymbol? type, string check) =>
        type is not null
        && Read(type).Any(exemption =>
            check.Equals(exemption.Check, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(exemption.Reason)
            && exemption.Attribute.ApplicationSyntaxReference is { } written
            && DunePaths.Normalize(written.SyntaxTree.FilePath) is var path
            && (IsFileType(type, path) || (check == MigrationTypeChange && IsMigrationFile(type, path))));

    public static IEnumerable<(AttributeData Attribute, string? Check, string? Reason)> Read(INamedTypeSymbol type)
    {
        foreach (var attribute in type.GetAttributes())
        {
            if (attribute.AttributeClass is not { } attributeClass
                || !attributeClass.Name.Equals(AttributeName, StringComparison.Ordinal)
                || !DuneSymbols.NamespaceOf(attributeClass).Equals(AttributeNamespace, StringComparison.Ordinal))
            {
                continue;
            }

            var arguments = attribute.ConstructorArguments;
            yield return (
                attribute,
                arguments.Length > 0 ? EnumMemberName(arguments[0]) : null,
                arguments.Length > 1 ? arguments[1].Value as string : null);
        }
    }

    public static bool IsFileType(INamedTypeSymbol? type, string normalizedPath) =>
        type is { ContainingType: null }
        && type.Name.Equals(System.IO.Path.GetFileNameWithoutExtension(normalizedPath), StringComparison.Ordinal);

    private static bool IsMigrationFile(INamedTypeSymbol type, string normalizedPath) =>
        type is { ContainingType: null }
        && type.Name.Equals(WithoutMigrationId(System.IO.Path.GetFileNameWithoutExtension(normalizedPath)), StringComparison.Ordinal);

    public static INamedTypeSymbol? TopLevelType(ISymbol? symbol)
    {
        INamedTypeSymbol? type = null;
        for (var current = symbol; current is not null; current = current.ContainingSymbol)
        {
            if (current is INamedTypeSymbol named)
            {
                type = named;
            }
        }

        return type;
    }

    public static INamedTypeSymbol? FeatureType(Compilation compilation, INamedTypeSymbol member, string feature)
    {
        var ns = DuneSymbols.NamespaceOf(member);
        var marker = ".Features." + feature;
        var index = ns.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0 || (ns.Length > index + marker.Length && ns[index + marker.Length] != '.'))
        {
            return null;
        }

        return compilation.GetTypeByMetadataName(ns.Substring(0, index + marker.Length) + "." + feature + "Feature");
    }

    private static string WithoutMigrationId(string fileName) =>
        fileName.Length > MigrationIdPrefixLength
        && fileName[MigrationIdPrefixLength - 1] == '_'
        && fileName.Take(MigrationIdPrefixLength - 1).All(char.IsDigit)
            ? fileName.Substring(MigrationIdPrefixLength)
            : fileName;

    private static string? EnumMemberName(TypedConstant constant) =>
        constant.Type is INamedTypeSymbol { TypeKind: TypeKind.Enum } type
            ? type.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(field => field.HasConstantValue && Equals(field.ConstantValue, constant.Value))?.Name
            : null;
}
