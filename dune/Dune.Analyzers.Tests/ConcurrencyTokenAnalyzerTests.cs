using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Dune.Analyzers.Tests;

public sealed class ConcurrencyTokenAnalyzerTests
{
    private const string Model = """
        namespace TemplateApp.Shared.Domain
        {
            public interface IOwnedResource
            {
                string OwnerId { get; }
            }
        }
        """;

    private const string Note = """
        using System;
        using TemplateApp.Shared.Domain;
        namespace TemplateApp.Features.Notes.Domain
        {
            public sealed class Note : IOwnedResource
            {
                public Guid Id { get; private set; }
                public string OwnerId { get; private set; } = "";
                public int Version { get; private set; }
            }
        }
        """;

    [Fact]
    public async Task TheReferenceShape_DomainVersionMarkedAsConcurrencyToken_Passes()
    {
        var diagnostics = await AnalyzeAsync(
            ("backend/Features/Notes/Domain/Note.cs", Note),
            ("backend/Features/Notes/Persistence/NoteConfiguration.cs", Configuration("Note", "builder.Property(n => n.Version).IsConcurrencyToken(false); builder.Property(n => n.Version).IsRequired().IsConcurrencyToken(true);")),
            ("backend/Features/Users/Domain/Profile.cs", Owned("Users", "Profile", "public string Name { get; set; } = \"\";")),
            ("backend/Features/Bills/Domain/Bill.cs", Owned("Bills", "Bill", "public int Version { get; private set; }")),
            ("backend/Features/Bills/Persistence/BillConfiguration.cs", Configuration("Bill", "builder.Property(b => b.Version).Labeled(\"version\").IsConcurrencyToken();", Feature: "Bills")),
            ("backend/Features/Bills/Persistence/PropertyLabels.cs", """
                using Microsoft.EntityFrameworkCore.Metadata.Builders;
                namespace TemplateApp.Features.Bills.Persistence
                {
                    public static class PropertyLabels
                    {
                        public static PropertyBuilder<T> Labeled<T>(this PropertyBuilder<T> property, string label) => property;
                    }
                }
                """),
            ("backend/Features/Users/Persistence/ProfileConfiguration.cs", Configuration("Profile", "builder.Property(p => p.Name);", Users: true, Exemption: "[DuneExemption(DuneCheck.ConcurrencyToken, \"El perfil no se edita.\")]")),
            ("backend/Features/Notes/Domain/Tag.cs", """
                using System;
                namespace TemplateApp.Features.Notes.Domain
                {
                    public sealed class Tag
                    {
                        public Guid Id { get; private set; }
                    }
                }
                """),
            ("backend/Features/Notes/Persistence/TagConfiguration.cs", Configuration("Tag", "builder.HasKey(t => t.Id);")),
            ("backend/Tests/NoteFixture.cs", Configuration("Note", "builder.Property(n => n.Version).IsRowVersion();", TypeName: "NoteFixtureConfiguration")),
            ("backend/Features/Notes/Persistence/Migrations/NotesDbContextModelSnapshot.cs", Configuration("Note", "builder.Property(n => n.Version).IsRowVersion();", TypeName: "SnapshotConfiguration")));

        Assert.Empty(Findings(diagnostics));
    }

    [Fact]
    public async Task Xmin_AConfigurationWithoutTheToken_AndAVersionThatIsNotTheDomainOne_Fail()
    {
        var diagnostics = await AnalyzeAsync(
            ("backend/Features/Notes/Domain/Note.cs", Note),
            ("backend/Features/Notes/Persistence/NoteConfiguration.cs", Configuration("Note", "builder.Property(n => n.Version).IsRowVersion();")),
            ("backend/Features/Tasks/Domain/Task.cs", Owned("Tasks", "Item", "public string Title { get; private set; } = \"\";")),
            ("backend/Features/Tasks/Persistence/ItemConfiguration.cs", Configuration("Item", "builder.Property(i => i.Title);", Users: false, Feature: "Tasks")),
            ("backend/Features/Bills/Domain/Bill.cs", Owned("Bills", "Bill", "public uint Version { get; private set; }")),
            ("backend/Features/Bills/Persistence/BillConfiguration.cs", Configuration("Bill", "builder.Property(b => b.Version).IsConcurrencyToken();", Feature: "Bills")),
            ("backend/Features/Cards/Domain/Card.cs", Owned("Cards", "Card", "public int Version { get; set; }")),
            ("backend/Features/Cards/Persistence/CardConfiguration.cs", Configuration("Card", "builder.Property(c => c.Version).IsConcurrencyToken();", Feature: "Cards")),
            ("backend/Features/Pins/Domain/Pin.cs", Owned("Pins", "Pin", "public int Version { get; private set; }")),
            ("backend/Features/Pins/Persistence/PinConfiguration.cs", Configuration("Pin", "builder.Property(p => p.Version).IsConcurrencyToken().IsConcurrencyToken(false);", Feature: "Pins")),
            ("backend/Features/Notes/Domain/Stamp.cs", """
                using System.ComponentModel.DataAnnotations;
                namespace TemplateApp.Features.Notes.Domain
                {
                    public sealed class Stamp
                    {
                        [Timestamp]
                        public byte[] Row { get; private set; } = [];
                    }
                }
                """));

        Assert.Equal(
            [
                ("backend/Features/Bills/Persistence/BillConfiguration.cs", "BillConfiguration", "pero la versión del dominio"),
                ("backend/Features/Cards/Persistence/CardConfiguration.cs", "CardConfiguration", "pero la versión del dominio"),
                ("backend/Features/Notes/Domain/Stamp.cs", "Row", "lleva [Timestamp]"),
                ("backend/Features/Notes/Persistence/NoteConfiguration.cs", "IsRowVersion", "usa xmin"),
                ("backend/Features/Notes/Persistence/NoteConfiguration.cs", "NoteConfiguration", "sin marcar su versión"),
                ("backend/Features/Pins/Persistence/PinConfiguration.cs", "PinConfiguration", "sin marcar su versión"),
                ("backend/Features/Tasks/Persistence/ItemConfiguration.cs", "ItemConfiguration", "sin marcar su versión"),
            ],
            Findings(diagnostics));
    }

    [Fact]
    public async Task AnExemptionWrittenOnTheEntityInsteadOfItsConfiguration_DoesNotExempt()
    {
        var diagnostics = await AnalyzeAsync(
            ("backend/Features/Notes/Domain/Note.cs", Owned("Notes", "Note", "public string Text { get; private set; } = \"\";", Exemption: "[TemplateApp.Shared.Architecture.DuneExemption(TemplateApp.Shared.Architecture.DuneCheck.ConcurrencyToken, \"No se edita.\")]")),
            ("backend/Features/Notes/Persistence/NoteConfiguration.cs", Configuration("Note", "builder.Property(n => n.Text);")));

        Assert.Equal(
            [("backend/Features/Notes/Persistence/NoteConfiguration.cs", "NoteConfiguration", "sin marcar su versión")],
            Findings(diagnostics));
    }

    private static string Owned(string feature, string entity, string member, string Exemption = "") => $$"""
        using System;
        using TemplateApp.Shared.Domain;
        namespace TemplateApp.Features.{{feature}}.Domain
        {
            {{Exemption}}
            public sealed class {{entity}} : IOwnedResource
            {
                public Guid Id { get; private set; }
                public string OwnerId { get; private set; } = "";
                {{member}}
            }
        }
        """;

    private static string Configuration(string entity, string body, bool Users = false, string Exemption = "", string Feature = "Notes", string? TypeName = null)
    {
        var feature = Users ? "Users" : Feature;
        return $$"""
            using Microsoft.EntityFrameworkCore;
            using Microsoft.EntityFrameworkCore.Metadata.Builders;
            using TemplateApp.Features.{{feature}}.Domain;
            using TemplateApp.Shared.Architecture;
            namespace TemplateApp.Features.{{feature}}.Persistence
            {
                {{Exemption}}
                public sealed class {{TypeName ?? entity + "Configuration"}} : IEntityTypeConfiguration<{{entity}}>
                {
                    public void Configure(EntityTypeBuilder<{{entity}}> builder)
                    {
                        {{body}}
                    }
                }
            }
            """;
    }

    private static Task<ImmutableArray<Diagnostic>> AnalyzeAsync(params (string Path, string Source)[] files) =>
        AnalyzerHost.AnalyzeAsync(
            new List<(string, string)>(files) { ("backend/Shared/Domain/IOwnedResource.cs", Model), (ExemptionFixture.Path, ExemptionFixture.Source) },
            AnalyzerHost.Only<ConcurrencyTokenAnalyzer>());

    private static (string Path, string Subject, string Kind)[] Findings(ImmutableArray<Diagnostic> diagnostics) =>
        diagnostics
            .Where(diagnostic => diagnostic.Id == "DUNE0038")
            .Select(diagnostic =>
            {
                var message = diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
                var subject = message.Substring(1, message.IndexOf('\'', 1) - 1);
                var kind = new[] { "pero la versión del dominio", "lleva [Timestamp]", "usa xmin", "sin marcar su versión" }.First(candidate => message.Contains(candidate, System.StringComparison.Ordinal));
                return (diagnostic.Location.SourceTree!.FilePath, subject, kind);
            })
            .OrderBy(finding => finding.FilePath, System.StringComparer.Ordinal)
            .ThenBy(finding => finding.subject, System.StringComparer.Ordinal)
            .ToArray();
}
