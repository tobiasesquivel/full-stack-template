using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Dune.Analyzers.Tests;

public sealed class OwnedResourceAccessAnalyzerTests
{
    private const string Model = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.EntityFrameworkCore;
        namespace Microsoft.AspNetCore.Routing
        {
            public interface IEndpointRouteBuilder { }
        }
        namespace TemplateApp.Shared.Domain
        {
            public interface IOwnedResource
            {
                string OwnerId { get; }
            }
        }
        namespace TemplateApp.Features.Auth.Contracts
        {
            using TemplateApp.Shared.Domain;
            public interface IAuthModule
            {
                Task<bool> HasPermissionAsync(string userId, string permission, CancellationToken ct);
                Task<bool> CanAccessAsync(string callerId, IOwnedResource resource, string permission, CancellationToken ct);
            }
        }
        namespace TemplateApp.Features.Notes.Access
        {
            public sealed class NotesPermissions
            {
                public const string Create = "Permissions.Notes.Create";
                public const string Read = "Permissions.Notes.Read";
            }
        }
        namespace TemplateApp.Features.Other.Access
        {
            public sealed class OtherPermissions
            {
                public const string Read = "Permissions.Other.Read";
            }
        }
        namespace TemplateApp.Features.Notes.Domain
        {
            using TemplateApp.Shared.Domain;
            public sealed class Note : IOwnedResource
            {
                public Guid Id { get; set; }
                public string OwnerId { get; set; } = "";
                public static Note Create(string ownerId) => new() { Id = Guid.NewGuid(), OwnerId = ownerId };
            }
        }
        namespace TemplateApp.Features.Notes.Persistence
        {
            using TemplateApp.Features.Notes.Domain;
            public sealed class NotesDbContext : DbContext
            {
                public DbSet<Note> Notes => Set<Note>();

                public override void AddRange(params object[] entities) => base.AddRange(entities);
            }
        }
        namespace TemplateApp.Features.Tasks.Access
        {
            using TemplateApp.Shared.Domain;
            public sealed class TasksPermissions
            {
                public const string Create = "Permissions.Tasks.Create";
                public const string Update = "Permissions.Tasks.Update";
            }
            public sealed record Caller(string Id)
            {
                public bool HasPermission(string permission) => permission.Length > 0;
                public bool CanAccess(IOwnedResource resource, string permission) => resource.OwnerId == Id || HasPermission(permission);
            }
        }
        namespace TemplateApp.Features.Tasks.Domain
        {
            using TemplateApp.Shared.Domain;
            public sealed class TaskItem : IOwnedResource
            {
                public Guid Id { get; set; }
                public string OwnerId { get; set; } = "";
            }
        }
        namespace TemplateApp.Features.Tasks.Persistence
        {
            using TemplateApp.Features.Tasks.Domain;
            public sealed class TasksDbContext : DbContext
            {
                public DbSet<TaskItem> TaskItems => Set<TaskItem>();
            }
        }
        """;

    private const string Exemption = """[TemplateApp.Shared.Architecture.DuneExemption(TemplateApp.Shared.Architecture.DuneCheck.OwnedResourceAccess, "Edita la nota de quien llama: la busca por su propio id.")]""";

    private static (string Path, string Source) Endpoint(string feature, string slice, string exemption = "") =>
        ($"backend/Features/{feature}/{slice}/{slice}Endpoint.cs", $$"""
            using Microsoft.AspNetCore.Routing;
            namespace TemplateApp.Features.{{feature}}.{{slice}};
            {{exemption}}
            public static class {{slice}}Endpoint
            {
                public static void Map(IEndpointRouteBuilder routes) { }
            }
            """);

    private static (string Path, string Source) Handler(string feature, string slice, string message, string body, string attribute = "") =>
        ($"backend/Features/{feature}/{slice}/{slice}{message}Handler.cs", $$"""
            using System;
            using System.Linq;
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.EntityFrameworkCore;
            using TemplateApp.Features.Auth.Contracts;
            using TemplateApp.Features.{{feature}}.Access;
            using TemplateApp.Features.{{feature}}.Domain;
            using TemplateApp.Features.{{feature}}.Persistence;
            using TemplateApp.Features.Other.Access;
            using TemplateApp.Shared.Domain;
            namespace TemplateApp.Features.{{feature}}.{{slice}};
            {{attribute}}
            public sealed partial record {{slice}}{{message}}(string CallerId, Guid Id)
            {
                public sealed class Handler({{feature}}DbContext db, IAuthModule auth, Caller caller)
                {
                    public async Task<int> Handle({{slice}}{{message}} message, CancellationToken ct)
                    {
            {{body}}
                    }
                }
            }
            """);

    private const string CallerStub = """
        namespace TemplateApp.Features.Notes.Access
        {
            public sealed record Caller(string Id);
        }
        """;

    [Fact]
    public async Task ChecksOfTheMonolithAndOfTheOwnProcess_OwnerScopedLists_AndADeclaredException_AreAccepted()
    {
        var diagnostics = await AnalyzeAsync(
            Handler("Notes", "GetNote", "Query", """
                        Owned? note = await db.Notes.Where(n => n.Id == message.Id).Select(n => new Owned(n.OwnerId)).SingleOrDefaultAsync(ct);
                        if (note is null)
                            return 404;

                        if (!await auth.CanAccessAsync(message.CallerId, note, NotesPermissions.Read, ct))
                            return 403;

                        return 200;
                    }

                    private sealed record Owned(string OwnerId) : IOwnedResource;

                    private static int Unused()
                    {
                        return 0;
                """),
            Handler("Notes", "CreateNote", "Command", """
                        if (!await auth.HasPermissionAsync(message.CallerId, NotesPermissions.Create, ct))
                            return 403;

                        db.Notes.Add(Note.Create(message.CallerId));
                        return 204;
                """),
            Handler("Notes", "StampNote", "Command", """
                        Note? note = await db.Notes.SingleOrDefaultAsync(n => n.Id == message.Id, ct);
                        if (note is null)
                            return 404;

                        if (!await auth.CanAccessAsync(message.CallerId, note, NotesPermissions.Read, ct))
                            return 403;

                        db.Add(new Tuple<string>(note.OwnerId));
                        return 204;
                """),
            Handler("Notes", "ListNotes", "Query", """
                        var notes = await db.Notes.Where(n => n.OwnerId == message.CallerId).ToListAsync(ct);
                        return notes.Count;
                """),
            Endpoint("Notes", "RenameMyNote", Exemption),
            Handler("Notes", "RenameMyNote", "Command", """
                        Note? note = await db.Notes.FirstOrDefaultAsync(n => n.OwnerId == message.CallerId, ct);
                        return note is null ? 404 : 204;
                """),
            Handler("Tasks", "UpdateTask", "Command", """
                        TaskItem? item = await db.TaskItems.FindAsync([message.Id], ct);
                        if (item is null)
                            return 404;

                        return caller.CanAccess(item, TasksPermissions.Update) ? 200 : 403;
                """),
            Handler("Tasks", "CreateTask", "Command", """
                        if (!caller.HasPermission(TasksPermissions.Create))
                            return 403;

                        db.Add(new TaskItem { Id = message.Id, OwnerId = caller.Id });
                        return 201;
                """),
            ("backend/Features/Notes/GetNote/GetNoteTests.cs", """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                using Microsoft.EntityFrameworkCore;
                using TemplateApp.Features.Notes.Domain;
                using TemplateApp.Features.Notes.Persistence;
                namespace TemplateApp.Features.Notes.GetNote;
                public sealed partial record SeedQuery(Guid Id)
                {
                    public sealed class Handler(NotesDbContext db)
                    {
                        public Task<Note?> Handle(SeedQuery query, CancellationToken ct) => db.Notes.SingleOrDefaultAsync(n => n.Id == query.Id, ct);
                    }
                }
                """),
            ("backend/Features/Notes/NoteReader.cs", """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                using Microsoft.EntityFrameworkCore;
                using TemplateApp.Features.Notes.Domain;
                using TemplateApp.Features.Notes.Persistence;
                namespace TemplateApp.Features.Notes;
                internal sealed class NoteReader(NotesDbContext db)
                {
                    public Task<Note?> ReadAsync(Guid id, CancellationToken ct) => db.Notes.SingleOrDefaultAsync(n => n.Id == id, ct);
                }
                """));

        Assert.Empty(Findings(diagnostics));
    }

    [Fact]
    public async Task LoadsWithoutCheck_ChecksWithAnotherPermission_AndAltasWithoutCreate_FailTheBuild()
    {
        var diagnostics = await AnalyzeAsync(
            Handler("Notes", "DeleteNote", "Command", """
                        Note? note = await db.Notes.SingleOrDefaultAsync(n => n.Id == message.Id, ct);
                        return note is null ? 404 : 204;
                """),
            Handler("Notes", "ArchiveNote", "Command", """
                        Note? note = await db.Notes.SingleOrDefaultAsync(n => n.Id == message.Id, ct);
                        if (note is null)
                            return 404;

                        return await auth.CanAccessAsync(message.CallerId, note, OtherPermissions.Read, ct) ? 204 : 403;
                """),
            Handler("Notes", "PinNote", "Command", """
                        Note? note = await db.Notes.FirstAsync(n => n.Id == message.Id, ct);
                        return await auth.CanAccessAsync(message.CallerId, note, "Permissions.Notes.Read", ct) ? 204 : 403;
                """),
            Handler("Notes", "ImportNote", "Command", """
                        db.Notes.AddRange(Note.Create(message.CallerId), Note.Create(message.CallerId));
                        return 204;
                """),
            Handler("Notes", "CopyNote", "Command", """
                        Note? note = await db.Notes.SingleOrDefaultAsync(n => n.Id == message.Id, ct);
                        if (note is null || !await auth.CanAccessAsync(message.CallerId, note, NotesPermissions.Read, ct))
                            return 403;

                        await db.Notes.AddAsync(Note.Create(message.CallerId), ct);
                        return 201;
                """),
            Handler("Notes", "TouchNote", "Command", """
                        Note? note = await db.Notes.SingleOrDefaultAsync(n => n.Id == message.Id, ct);
                        return note is null ? 404 : 204;
                """, Exemption),
            Handler("Notes", "BulkNote", "Command", """
                        db.AddRange(Note.Create(message.CallerId), Note.Create(message.CallerId));
                        return 204;
                """),
            Handler("Notes", "SeedNotes", "Command", """
                        await db.AddRangeAsync(new System.Collections.Generic.List<Note> { Note.Create(message.CallerId) }, ct);
                        return 204;
                """),
            Handler("Notes", "ImportNotes", "Command", """
                        db.AddRange([Note.Create(message.CallerId), .. new[] { Note.Create(message.CallerId) }]);
                        return 204;
                """),
            Handler("Notes", "EnterNote", "Command", """
                        db.Entry(new Note { Id = message.Id, OwnerId = message.CallerId }).State = EntityState.Added;
                        return 204;
                """),
            Handler("Notes", "WrapNotes", "Command", """
                        if (!await auth.HasPermissionAsync(message.CallerId, NotesPermissions.Create, ct))
                            return 403;

                        db.AddRange(new System.Collections.Generic.List<object>(new object[] { Note.Create(message.CallerId) }));
                        return 204;
                """),
            Handler("Notes", "CloneNotes", "Command", """
                        await db.AddRangeAsync([message.Id == Guid.Empty ? Note.Create(message.CallerId) : Note.Create("otro")], ct);
                        return 204;
                """),
            Handler("Notes", "DraftNote", "Command", """
                        if (!await auth.HasPermissionAsync(message.CallerId, NotesPermissions.Read, ct))
                            return 403;

                        db.Notes.Add(Note.Create(message.CallerId));
                        return 204;
                """));

        Assert.Equal(
            new[]
            {
                ("backend/Features/Notes/ArchiveNote/ArchiveNoteCommandHandler.cs", 20, "carga 'Note'"),
                ("backend/Features/Notes/BulkNote/BulkNoteCommandHandler.cs", 20, "da de alta 'Note'"),
                ("backend/Features/Notes/CloneNotes/CloneNotesCommandHandler.cs", 20, "da de alta 'Note'"),
                ("backend/Features/Notes/CopyNote/CopyNoteCommandHandler.cs", 24, "da de alta 'Note'"),
                ("backend/Features/Notes/DeleteNote/DeleteNoteCommandHandler.cs", 20, "carga 'Note'"),
                ("backend/Features/Notes/DraftNote/DraftNoteCommandHandler.cs", 23, "da de alta 'Note'"),
                ("backend/Features/Notes/EnterNote/EnterNoteCommandHandler.cs", 20, "da de alta 'Note'"),
                ("backend/Features/Notes/ImportNote/ImportNoteCommandHandler.cs", 20, "da de alta 'Note'"),
                ("backend/Features/Notes/ImportNotes/ImportNotesCommandHandler.cs", 20, "da de alta 'Note'"),
                ("backend/Features/Notes/PinNote/PinNoteCommandHandler.cs", 20, "carga 'Note'"),
                ("backend/Features/Notes/SeedNotes/SeedNotesCommandHandler.cs", 20, "da de alta 'Note'"),
                ("backend/Features/Notes/TouchNote/TouchNoteCommandHandler.cs", 20, "carga 'Note'"),
            },
            Findings(diagnostics));
    }

    [Fact]
    public async Task TheTestsProject_IsNotReviewed()
    {
        var diagnostics = await AnalyzerHost.AnalyzeProjectAsync(
            "TemplateApp",
            ImmutableDictionary<string, string>.Empty.Add(HostBoundaryAnalyzer.ProjectPathOption, "backend/Tests/"),
            new List<(string, string)>
            {
                ("backend/Model.cs", Model),
                ("backend/Notes/Caller.cs", CallerStub),
                (ExemptionFixture.Path, ExemptionFixture.Source),
                Handler("Notes", "DeleteNote", "Command", """
                            Note? note = await db.Notes.SingleOrDefaultAsync(n => n.Id == message.Id, ct);
                            return note is null ? 404 : 204;
                    """),
            },
            System.Array.Empty<MetadataReference>(),
            AnalyzerHost.Only<OwnedResourceAccessAnalyzer>());

        Assert.Empty(Findings(diagnostics));
    }

    private static Task<ImmutableArray<Diagnostic>> AnalyzeAsync(params (string Path, string Source)[] files) =>
        AnalyzerHost.AnalyzeAsync(
            new List<(string, string)>(files) { ("backend/Model.cs", Model), ("backend/Notes/Caller.cs", CallerStub), (ExemptionFixture.Path, ExemptionFixture.Source) },
            AnalyzerHost.Only<OwnedResourceAccessAnalyzer>());

    private static (string Path, int Line, string Kind)[] Findings(ImmutableArray<Diagnostic> diagnostics) =>
        diagnostics
            .Where(diagnostic => diagnostic.Id == "DUNE0037")
            .Select(diagnostic =>
            {
                var message = diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
                var start = message.IndexOf("' ", System.StringComparison.Ordinal) + 2;
                var end = new[] { message.IndexOf(", que", start, System.StringComparison.Ordinal), message.IndexOf(" (", start, System.StringComparison.Ordinal) }.Where(index => index > 0).Min();
                return (
                    diagnostic.Location.SourceTree!.FilePath,
                    diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1,
                    message.Substring(start, end - start));
            })
            .OrderBy(finding => finding.FilePath, System.StringComparer.Ordinal)
            .ToArray();
}
