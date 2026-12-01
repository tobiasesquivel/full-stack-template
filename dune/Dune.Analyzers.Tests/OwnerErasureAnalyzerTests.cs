using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Dune.Analyzers.Tests;

public sealed class OwnerErasureAnalyzerTests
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

    private const string Ownership = """
        using System;
        using System.Linq.Expressions;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.EntityFrameworkCore.Metadata.Builders;
        namespace TemplateApp.Infrastructure.Persistence.Ownership
        {
            public interface IAccountClosureParticipant
            {
                Task EraseAsync(string ownerId, CancellationToken ct);
            }

            public static class OwnerErasure
            {
                public static EntityTypeBuilder<T> ErasedWithOwner<T>(this EntityTypeBuilder<T> builder, Expression<Func<T, string>> owner)
                    where T : class => builder;
            }

            public sealed class Services
            {
                public Services AddScoped<TService, TImplementation>() where TImplementation : TService => this;
            }
        }
        """;

    [Fact]
    public async Task AFeatureThatErasesItsRowsAndRegistersItsParticipant_AndAnExemptFeature_Pass()
    {
        var diagnostics = await AnalyzeAsync(
            ("backend/Features/Notes/Domain/Note.cs", Owned("Notes", "Note")),
            ("backend/Features/Notes/Persistence/NoteConfiguration.cs", Configuration("Notes", "Note", "builder.ErasedWithOwner(n => n.OwnerId).HasKey(n => n.Id);")),
            ("backend/Features/Notes/DeleteOwnedNotes/DeleteOwnedNotes.cs", Participant("Notes")),
            ("backend/Features/Notes/NotesFeature.cs", Feature("Notes", "services.AddScoped<IAccountClosureParticipant, DeleteOwnedNotes.DeleteOwnedNotes>();")),
            ("backend/Features/Notes/Domain/Tag.cs", """
                namespace TemplateApp.Features.Notes.Domain
                {
                    public sealed class Tag
                    {
                        public int Id { get; private set; }
                    }
                }
                """),
            ("backend/Features/Notes/Persistence/TagConfiguration.cs", Configuration("Notes", "Tag", "builder.HasKey(t => t.Id);")),
            ("backend/Features/Users/Domain/Profile.cs", Owned("Users", "Profile")),
            ("backend/Features/Users/Persistence/ProfileConfiguration.cs", Configuration("Users", "Profile", "builder.ErasedWithOwner(p => p.OwnerId);")),
            ("backend/Features/Users/UsersFeature.cs", Feature("Users", string.Empty, "[DuneExemption(DuneCheck.ClosureParticipant, \"Users orquesta el cierre y borra el perfil.\")]")),
            ("backend/Infrastructure/Persistence/Idempotency/KeyConfiguration.cs", """
                using Microsoft.EntityFrameworkCore;
                using Microsoft.EntityFrameworkCore.Metadata.Builders;
                using TemplateApp.Infrastructure.Persistence.Ownership;
                namespace TemplateApp.Infrastructure.Persistence.Idempotency
                {
                    public sealed class Key
                    {
                        public string OwnerId { get; private set; } = "";
                    }

                    public sealed class KeyConfiguration : IEntityTypeConfiguration<Key>
                    {
                        public void Configure(EntityTypeBuilder<Key> builder) => builder.ErasedWithOwner(k => k.OwnerId);
                    }
                }
                """),
            ("backend/Tests/NoteFixtureConfiguration.cs", Configuration("Notes", "Note", "builder.HasKey(n => n.Id);", TypeName: "NoteFixtureConfiguration")));

        Assert.Empty(Findings(diagnostics));
    }

    [Fact]
    public async Task AnOwnedEntityConfiguredWithoutErasure_AndAFeatureThatErasesWithoutAParticipant_Fail()
    {
        var diagnostics = await AnalyzeAsync(
            ("backend/Features/Bills/Domain/Bill.cs", Owned("Bills", "Bill")),
            ("backend/Features/Bills/Persistence/BillConfiguration.cs", Configuration("Bills", "Bill", "builder.HasKey(b => b.Id);")),
            ("backend/Features/Cards/Domain/Card.cs", Owned("Cards", "Card")),
            ("backend/Features/Cards/Persistence/CardConfiguration.cs", Configuration("Cards", "Card", "builder.ErasedWithOwner(c => c.OwnerId);")),
            ("backend/Features/Cards/DeleteOwnedCards/DeleteOwnedCards.cs", Participant("Cards")),
            ("backend/Features/Cards/CardsFeature.cs", Feature("Cards", string.Empty)),
            ("backend/Features/Pins/Domain/Pin.cs", Owned("Pins", "Pin")),
            ("backend/Features/Pins/Persistence/PinConfiguration.cs", Configuration("Pins", "Pin", "builder.ErasedWithOwner(p => p.OwnerId);", Exemption: "[DuneExemption(DuneCheck.ClosureParticipant, \"Escrita en la configuración, no en la feature.\")]")),
            ("backend/Features/Pins/PinsFeature.cs", Feature("Pins", string.Empty)));

        Assert.Equal(
            [
                ("backend/Features/Bills/Persistence/BillConfiguration.cs", "BillConfiguration", "sin declarar que sus filas se borran"),
                ("backend/Features/Cards/Persistence/CardConfiguration.cs", "Cards", "no participa del cierre"),
                ("backend/Features/Pins/Persistence/PinConfiguration.cs", "Pins", "no participa del cierre"),
            ],
            Findings(diagnostics));
    }

    private static string Owned(string feature, string entity) => $$"""
        using System;
        using TemplateApp.Shared.Domain;
        namespace TemplateApp.Features.{{feature}}.Domain
        {
            public sealed class {{entity}} : IOwnedResource
            {
                public Guid Id { get; private set; }
                public string OwnerId { get; private set; } = "";
            }
        }
        """;

    private static string Configuration(string feature, string entity, string body, string Exemption = "", string? TypeName = null) => $$"""
        using Microsoft.EntityFrameworkCore;
        using Microsoft.EntityFrameworkCore.Metadata.Builders;
        using TemplateApp.Features.{{feature}}.Domain;
        using TemplateApp.Infrastructure.Persistence.Ownership;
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

    private static string Participant(string feature) => $$"""
        using System.Threading;
        using System.Threading.Tasks;
        using TemplateApp.Infrastructure.Persistence.Ownership;
        namespace TemplateApp.Features.{{feature}}.DeleteOwned{{feature}}
        {
            public sealed class DeleteOwned{{feature}} : IAccountClosureParticipant
            {
                public Task EraseAsync(string ownerId, CancellationToken ct) => Task.CompletedTask;
            }
        }
        """;

    private static string Feature(string feature, string body, string Exemption = "") => $$"""
        using TemplateApp.Infrastructure.Persistence.Ownership;
        using TemplateApp.Shared.Architecture;
        namespace TemplateApp.Features.{{feature}}
        {
            {{Exemption}}
            public sealed class {{feature}}Feature
            {
                public void AddServices(Services services)
                {
                    {{body}}
                }
            }
        }
        """;

    private static Task<ImmutableArray<Diagnostic>> AnalyzeAsync(params (string Path, string Source)[] files) =>
        AnalyzerHost.AnalyzeAsync(
            new List<(string, string)>(files)
            {
                ("backend/Shared/Domain/IOwnedResource.cs", Model),
                ("backend/Infrastructure/Persistence/Ownership/OwnerErasure.cs", Ownership),
                (ExemptionFixture.Path, ExemptionFixture.Source),
            },
            AnalyzerHost.Only<OwnerErasureAnalyzer>());

    private static (string Path, string Subject, string Kind)[] Findings(ImmutableArray<Diagnostic> diagnostics) =>
        diagnostics
            .Where(diagnostic => diagnostic.Id == "DUNE0039")
            .Select(diagnostic =>
            {
                var message = diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
                var subject = message.Substring(1, message.IndexOf('\'', 1) - 1);
                var kind = new[] { "sin declarar que sus filas se borran", "no participa del cierre" }.First(candidate => message.Contains(candidate, System.StringComparison.Ordinal));
                return (diagnostic.Location.SourceTree!.FilePath, subject, kind);
            })
            .OrderBy(finding => finding.FilePath, System.StringComparer.Ordinal)
            .ThenBy(finding => finding.subject, System.StringComparer.Ordinal)
            .ToArray();
}
