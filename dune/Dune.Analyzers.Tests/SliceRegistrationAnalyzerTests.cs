using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Dune.Analyzers.Tests;

public sealed class SliceRegistrationAnalyzerTests
{
    private const string FeatureFile = "backend/Features/Invoices/InvoicesFeature.cs";

    private const string IssueInvoiceRoute = "IssueInvoice.IssueInvoiceEndpoint.Map(invoices);";
    private const string GetInvoiceRoute = "GetInvoice.GetInvoiceEndpoint.Map(invoices);";
    private const string IssueReceiptRoute = "IssueReceipt.IssueReceiptEndpoint.Map(invoices);";
    private const string SyncInvoiceRoute = "SyncInvoice.SyncInvoiceEndpoint.Map(internalApi);";
    private const string IssueInvoiceHandler = "services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Atomic);";
    private const string GetInvoiceHandler = "services.AddMediatorHandler<GetInvoice.GetInvoiceQuery.Handler>(MediatorTransaction.None);";
    private const string SyncInvoiceHandler = "services.AddMediatorHandler<SyncInvoice.SyncInvoiceCommand.Handler>(MediatorTransaction.Atomic);";

    private const string Platform = """
        namespace Microsoft.AspNetCore.Routing
        {
            public interface IEndpointRouteBuilder { }
            public sealed class RouteGroupBuilder : IEndpointRouteBuilder { }
        }

        namespace TemplateApp.Infrastructure.Messaging.Mediator
        {
            public enum MediatorTransaction
            {
                None,
                Atomic,
                Eager,
            }
        }

        namespace TemplateApp.Infrastructure.Messaging
        {
            public static class MessagingRegistration
            {
                public static TemplateApp.Infrastructure.Hosting.IServices AddMediatorHandler<THandler>(this TemplateApp.Infrastructure.Hosting.IServices services, TemplateApp.Infrastructure.Messaging.Mediator.MediatorTransaction transaction) => services;
            }
        }

        namespace TemplateApp.Infrastructure.Hosting
        {
            public interface IServices { }

            public interface IFeature
            {
                void AddServices(IServices services);
                void MapEndpoints(Microsoft.AspNetCore.Routing.RouteGroupBuilder api);
                void MapInternalEndpoints(Microsoft.AspNetCore.Routing.RouteGroupBuilder internalApi) { }
            }
        }
        """;

    private static readonly string[] AllRegistrations =
    {
        IssueInvoiceRoute,
        GetInvoiceRoute,
        IssueReceiptRoute,
        SyncInvoiceRoute,
        IssueInvoiceHandler,
        GetInvoiceHandler,
        SyncInvoiceHandler,
    };

    [Fact]
    public async Task EverySliceRegistered_AndAnExemptSliceWithoutHandler_IsAccepted()
    {
        var diagnostics = await AnalyzeAsync(Feature(AllRegistrations));

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(IssueInvoiceRoute, "backend/Features/Invoices/IssueInvoice/IssueInvoiceEndpoint.cs", "'IssueInvoiceEndpoint' no está registrado en InvoicesFeature: agregá la línea que corresponde (Dune no sabe si la ruta es pública o interna): si es pública, \"IssueInvoice.IssueInvoiceEndpoint.Map(invoices);\" como línea suelta del cuerpo de MapEndpoints de backend/Features/Invoices/InvoicesFeature.cs (elegí el grupo según el prefijo que le toca a esta ruta: invoices o api); si es interna, \"IssueInvoice.IssueInvoiceEndpoint.Map(internalApi);\" en MapInternalEndpoints")]
    [InlineData(GetInvoiceRoute, "backend/Features/Invoices/GetInvoice/GetInvoiceEndpoint.cs", "\"GetInvoice.GetInvoiceEndpoint.Map(invoices);\" como línea suelta del cuerpo de MapEndpoints de backend/Features/Invoices/InvoicesFeature.cs")]
    [InlineData(SyncInvoiceRoute, "backend/Features/Invoices/SyncInvoice/SyncInvoiceEndpoint.cs", "\"SyncInvoice.SyncInvoiceEndpoint.Map(internalApi);\" en MapInternalEndpoints")]
    public async Task ARouteWithoutItsMap_Fails_WithTheLineToAdd(string removed, string slicePath, string expected)
    {
        var diagnostics = await AnalyzeAsync(Feature(AllRegistrations.Where(line => line != removed)));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DUNE0036", diagnostic.Id);
        Assert.Contains(expected, diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Equal(slicePath, diagnostic.Location.SourceTree!.FilePath);
        Assert.Equal(FeatureFile, Assert.Single(diagnostic.AdditionalLocations).SourceTree!.FilePath);
    }

    [Theory]
    [InlineData(IssueInvoiceHandler, "backend/Features/Invoices/IssueInvoice/IssueInvoiceCommandHandler.cs", "'IssueInvoiceCommand.Handler' no está registrado en el mediator: agregá \"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.<Clase>);\" como línea suelta del cuerpo de AddServices de backend/Features/Invoices/InvoicesFeature.cs; Dune no puede deducir la clase de un comando, elegila: Atomic si el comando es todo o nada, Eager si el handler necesita la transacción de EF del outbox de Wolverine (arranca una saga), o None si una escritura tiene que quedar aunque responda un error")]
    [InlineData(GetInvoiceHandler, "backend/Features/Invoices/GetInvoice/GetInvoiceQueryHandler.cs", "'GetInvoiceQuery.Handler' no está registrado en el mediator: agregá \"services.AddMediatorHandler<GetInvoice.GetInvoiceQuery.Handler>(MediatorTransaction.None);\" como línea suelta del cuerpo de AddServices de backend/Features/Invoices/InvoicesFeature.cs; sin esa línea")]
    public async Task AHandlerWithoutItsRegistration_Fails_WithTheLineToAdd(string removed, string handlerPath, string expected)
    {
        var diagnostics = await AnalyzeAsync(Feature(AllRegistrations.Where(line => line != removed)));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DUNE0036", diagnostic.Id);
        Assert.Contains(expected, diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Equal(handlerPath, diagnostic.Location.SourceTree!.FilePath);
    }

    [Fact]
    public async Task TheRouteOfAnExemptSlice_IsStillRequired()
    {
        var diagnostics = await AnalyzeAsync(Feature(AllRegistrations.Where(line => line != IssueReceiptRoute)));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("'IssueReceiptEndpoint' no está registrado en InvoicesFeature: agregá la línea que corresponde (Dune no sabe si la ruta es pública o interna): si es pública, \"IssueReceipt.IssueReceiptEndpoint.Map(invoices);\"", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Equal("backend/Features/Invoices/IssueReceipt/IssueReceiptEndpoint.cs", diagnostic.Location.SourceTree!.FilePath);
    }

    [Fact]
    public async Task ACommandOfAFeatureThatOwnsItsTransaction_SuggestsNone()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler),
            attribute: "[DuneExemption(DuneCheck.TransactionOwner, \"Corre en su propio proceso.\")]"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("\"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.None);\" como línea suelta del cuerpo de AddServices de backend/Features/Invoices/InvoicesFeature.cs (InvoicesFeature maneja su transacción: DuneCheck.TransactionOwner)", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHandlerRegisteredWithoutAWrittenTransaction_Fails()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler)
                .Append("var transaction = MediatorTransaction.Atomic;")
                .Append("services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(transaction);")));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("'IssueInvoiceCommand.Handler' se registra en InvoicesFeature sin la clase de transacción escrita, y DUNE0022 y DUNE0029 la leen de esa línea: reemplazá esa línea de AddServices por \"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.<Clase>);\", con la clase que ya usaba (None, Atomic o Eager)", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHandlerRegisteredWithAConstant_KeepsItsTransactionInTheLineToWrite()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler)
                .Append("const MediatorTransaction transaction = MediatorTransaction.Eager;")
                .Append("services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(transaction);")));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("reemplazá esa línea de AddServices por \"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Eager);\"", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("Atomic", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARegistrationThatNeverRuns_DoesNotCount()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler && line != IssueInvoiceRoute),
            servicesExtra: "if (false) { " + IssueInvoiceHandler + " }",
            mapExtra: "if (false) { " + IssueInvoiceRoute + " }"));

        Assert.Equal(2, diagnostics.Length);
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().StartsWith("'IssueInvoiceEndpoint' se registra fuera de una línea suelta", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().StartsWith("'IssueInvoiceCommand.Handler' se registra fuera de una línea suelta", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARegistrationInAHelperNobodyCalls_DoesNotCount()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler),
            helper: IssueInvoiceHandler,
            callHelper: false));

        var diagnostic = Assert.Single(diagnostics);
        Assert.StartsWith("'IssueInvoiceCommand.Handler' se registra fuera de una línea suelta", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHandlerWithAGeneratedPart_IsReportedInTheWrittenFile()
    {
        var files = Feature(AllRegistrations.Where(line => line != IssueInvoiceHandler)).ToList();
        files.Insert(0, ("backend/Features/Invoices/IssueInvoice/A.g.cs", """
            // <auto-generated/>
            namespace TemplateApp.Features.Invoices.IssueInvoice;
            internal sealed partial record IssueInvoiceCommand
            {
                public sealed partial class Handler
                {
                }
            }
            """));
        var written = files.FindIndex(file => file.Path.EndsWith("IssueInvoiceCommandHandler.cs", StringComparison.Ordinal));
        files[written] = (files[written].Path, files[written].Source.Replace("public sealed class Handler", "public sealed partial class Handler", StringComparison.Ordinal));

        var diagnostic = Assert.Single(await AnalyzeAsync(files.ToArray()));
        Assert.Equal("backend/Features/Invoices/IssueInvoice/IssueInvoiceCommandHandler.cs", diagnostic.Location.SourceTree!.FilePath);
    }

    [Fact]
    public async Task TheSuggestedGroup_IsTheValueOfANamedArgument()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != GetInvoiceRoute && line != IssueInvoiceRoute)
                .Append("IssueInvoice.IssueInvoiceEndpoint.Map(invoices: invoices);")));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("\"GetInvoice.GetInvoiceEndpoint.Map(invoices);\" como línea suelta del cuerpo de MapEndpoints", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutSiblingRoutes_TheSuggestedGroup_IsTheDeclaredOne()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != GetInvoiceRoute && line != IssueInvoiceRoute && line != IssueReceiptRoute)));

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Contains(".Map(invoices);\" como línea suelta del cuerpo de MapEndpoints", diagnostic.GetMessage(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheFirstHandlerOfAFeature_NamesTheUsingsItNeeds()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => !line.StartsWith("services.", StringComparison.Ordinal)),
            messagingUsings: false));

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Contains(
            "como línea suelta del cuerpo de AddServices de backend/Features/Invoices/InvoicesFeature.cs (con \"using TemplateApp.Infrastructure.Messaging;\" y \"using TemplateApp.Infrastructure.Messaging.Mediator;\" arriba del archivo)",
            diagnostic.GetMessage(),
            StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARegistrationInAHelper_DoesNotCount_AndSaysToMoveIt()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler),
            helper: IssueInvoiceHandler));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("'IssueInvoiceCommand.Handler' se registra fuera de una línea suelta de AddServices de backend/Features/Invoices/InvoicesFeature.cs sobre su parámetro (en otro archivo, un ayudante, un bloque, otra colección o donde no corre), y el host solo corre AddServices: movelo a \"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Atomic);\" como línea suelta del cuerpo de AddServices", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARegistrationHiddenInAnExpressionThatNeverRuns_DoesNotCount()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler),
            servicesExtra: "if (false && services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Atomic) is not null) { }"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.StartsWith("'IssueInvoiceCommand.Handler' se registra fuera de una línea suelta", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARegistrationOnAnotherCollection_DoesNotCount()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler),
            servicesExtra: "new Other().AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Atomic);",
            extraMembers: "private sealed class Other : IServices { }"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.StartsWith("'IssueInvoiceCommand.Handler' se registra fuera de una línea suelta", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOverloadTheHostNeverCalls_DoesNotCount()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler && line != IssueInvoiceRoute),
            extraMembers: "private void AddServices(IServices services, int unused) { " + IssueInvoiceHandler + " }\nprivate void MapEndpoints(RouteGroupBuilder invoices, int unused) { " + IssueInvoiceRoute + " }"));

        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Contains("fuera de una línea suelta", diagnostic.GetMessage(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnExplicitInterfaceImplementation_Counts()
    {
        var files = Feature(AllRegistrations)
            .Select(file => file.Path == FeatureFile
                ? (file.Path, file.Source
                    .Replace("public void AddServices(", "void IFeature.AddServices(", StringComparison.Ordinal)
                    .Replace("public void MapEndpoints(", "void IFeature.MapEndpoints(", StringComparison.Ordinal)
                    .Replace("public void MapInternalEndpoints(", "void IFeature.MapInternalEndpoints(", StringComparison.Ordinal))
                : file)
            .ToArray();

        Assert.Empty(await AnalyzeAsync(files));
    }

    [Fact]
    public async Task ARegistrationInAGeneratedFeatureFile_DoesNotCount()
    {
        var files = Feature(AllRegistrations)
            .Select(file => file.Path == FeatureFile ? (file.Path, "// <auto-generated/>\n" + file.Source) : file)
            .ToArray();

        var diagnostics = await AnalyzeAsync(files);

        Assert.Equal(7, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Contains("fuera de una línea suelta", diagnostic.GetMessage(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task AGroupDeclaredInsideABlock_IsNotSuggested()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != GetInvoiceRoute && line != IssueInvoiceRoute && line != IssueReceiptRoute),
            mapExtra: "if (true) { RouteGroupBuilder local = api; }",
            declareInvoices: false));

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Contains(".Map(api);\" como línea suelta del cuerpo de MapEndpoints", diagnostic.GetMessage(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARegistrationMovedToAnotherFile_KeepsItsTransaction()
    {
        var diagnostics = await AnalyzeAsync(
            Feature(AllRegistrations.Where(line => line != IssueInvoiceHandler))
                .Append(("backend/Features/Invoices/InvoiceRegistrations.cs", """
                    using TemplateApp.Infrastructure.Hosting;
                    using TemplateApp.Infrastructure.Messaging;
                    using TemplateApp.Infrastructure.Messaging.Mediator;
                    namespace TemplateApp.Features.Invoices;
                    internal static class InvoiceRegistrations
                    {
                        public static void Add(IServices services) =>
                            services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Eager);
                    }
                    """))
                .ToArray());

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("se registra fuera de una línea suelta de AddServices", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("movelo a \"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Eager);\"", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnInternalRoute_GetsTheGroupDeclaredInMapInternalEndpoints()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != SyncInvoiceRoute),
            internalExtra: "RouteGroupBuilder internalInvoices = internalApi;"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("\"SyncInvoice.SyncInvoiceEndpoint.Map(internalInvoices);\" en MapInternalEndpoints", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SeveralSiblingGroups_AskToChooseOne()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueReceiptRoute && line != GetInvoiceRoute)
                .Append("GetInvoice.GetInvoiceEndpoint.Map(other);"),
            mapExtra: "",
            declareOther: true));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("\"IssueReceipt.IssueReceiptEndpoint.Map(invoices);\" como línea suelta del cuerpo de MapEndpoints de backend/Features/Invoices/InvoicesFeature.cs (elegí el grupo según el prefijo que le toca a esta ruta: invoices, other o api)", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMisplacedRegistrationWithAnUnreadableTransaction_DoesNotSuggestADefault()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler),
            servicesExtra: "AddWith(services, MediatorTransaction.Eager);",
            extraMembers: "private static void AddWith(IServices target, MediatorTransaction transaction) { target.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(transaction); }"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("movelo a \"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.<Clase>);\"", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("con la clase que ya usaba (None, Atomic o Eager), que Dune no puede leer de esa llamada", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("Atomic);", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMisplacedRoute_KeepsTheGroupItUsed()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != SyncInvoiceRoute),
            internalExtra: "if (true) { RouteGroupBuilder permissionRoutes = internalApi; SyncInvoice.SyncInvoiceEndpoint.Map(permissionRoutes); }"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("\"SyncInvoice.SyncInvoiceEndpoint.Map(permissionRoutes);\" en MapInternalEndpoints (con el grupo que ya usa, permissionRoutes; si está declarado dentro de un bloque, sacá su declaración a una línea suelta antes de esta)", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingRoute_AsksToChoose_WhenAnotherGroupIsDeclared()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueReceiptRoute),
            declareOther: true));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("\"IssueReceipt.IssueReceiptEndpoint.Map(invoices);\" como línea suelta del cuerpo de MapEndpoints de backend/Features/Invoices/InvoicesFeature.cs (elegí el grupo según el prefijo que le toca a esta ruta: invoices, other o api)", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AGroupWithAVerbatimName_KeepsItsAt()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != SyncInvoiceRoute),
            internalExtra: "RouteGroupBuilder @internal = internalApi;"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("\"SyncInvoice.SyncInvoiceEndpoint.Map(@internal);\" en MapInternalEndpoints", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARouteMovedToAHelper_DoesNotSuggestTheHelpersParameter()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != SyncInvoiceRoute),
            internalExtra: "MapSync(internalApi);",
            extraMembers: "private static void MapSync(RouteGroupBuilder routes) { SyncInvoice.SyncInvoiceEndpoint.Map(routes); }"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.DoesNotContain("Map(routes)", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("\"SyncInvoice.SyncInvoiceEndpoint.Map(internalApi);\" en MapInternalEndpoints", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SiblingsThatBuildTheirGroupInsideMap_AskToExtractIt()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueReceiptRoute && line != GetInvoiceRoute && line != IssueInvoiceRoute)
                .Append("GetInvoice.GetInvoiceEndpoint.Map(Group(api));")
                .Append("IssueInvoice.IssueInvoiceEndpoint.Map(Group(api));"),
            declareInvoices: false,
            extraMembers: "private static RouteGroupBuilder Group(RouteGroupBuilder api) => api;"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("\"IssueReceipt.IssueReceiptEndpoint.Map(grupo);\" como línea suelta del cuerpo de MapEndpoints de backend/Features/Invoices/InvoicesFeature.cs (las otras rutas de MapEndpoints arman su grupo dentro de Map: declará en una línea suelta el grupo que le toca a esta ruta, RouteGroupBuilder grupo = ...;)", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AConditionalMapAlreadyInPlace_OnlyAsksToRemoveTheAttribute()
    {
        var files = Feature(AllRegistrations)
            .Select(file => file.Path.EndsWith("IssueReceiptEndpoint.cs", StringComparison.Ordinal)
                ? (file.Path, file.Source.Replace(
                    "    public static void Map(",
                    "    [System.Diagnostics.Conditional(\"NEVER_DEFINED\")]\n    public static void Map(",
                    StringComparison.Ordinal))
                : file)
            .ToArray();

        var diagnostic = Assert.Single(await AnalyzeAsync(files));
        Assert.Equal("'IssueReceiptEndpoint' tiene su Map(IEndpointRouteBuilder) marcado con [Conditional], y según cómo se compile el compilador puede omitir la llamada: sacale el atributo; su registro en InvoicesFeature ya está en su lugar", diagnostic.GetMessage());
    }

    [Fact]
    public async Task AGroupOfALocalFunction_IsNotSuggested()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != SyncInvoiceRoute),
            internalExtra: "void Local(RouteGroupBuilder routes) { RouteGroupBuilder live = routes; SyncInvoice.SyncInvoiceEndpoint.Map(live); } Local(internalApi);"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.DoesNotContain("Map(live)", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("\"SyncInvoice.SyncInvoiceEndpoint.Map(internalApi);\" en MapInternalEndpoints", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnInternalSubgroup_DoesNotHideTheBaseGroup()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != SyncInvoiceRoute),
            internalExtra: "RouteGroupBuilder permissions = internalApi; IssueInvoice.IssueInvoiceEndpoint.Map(permissions);"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("\"SyncInvoice.SyncInvoiceEndpoint.Map(permissions);\" en MapInternalEndpoints (elegí el grupo según el prefijo que le toca a esta ruta: permissions o internalApi)", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARegionThatMentionsAutoGenerated_IsNotGeneratedCode()
    {
        var files = Feature(AllRegistrations)
            .Select(file => file.Path == FeatureFile
                ? (file.Path, "#region Convenciones de <auto-generated>\n" + file.Source + "\n#endregion\n")
                : file)
            .ToArray();

        Assert.Empty(await AnalyzeAsync(files));
    }

    [Fact]
    public async Task AMapWithAnOptionalArgument_StillCountsWhenCalledWithTheGroup()
    {
        var files = Feature(AllRegistrations)
            .Select(file => file.Path.EndsWith("IssueReceiptEndpoint.cs", StringComparison.Ordinal)
                ? (file.Path, file.Source.Replace("Map(IEndpointRouteBuilder invoices)", "Map(IEndpointRouteBuilder invoices, string path = \"/receipts\")", StringComparison.Ordinal))
                : file)
            .ToArray();

        Assert.Empty(await AnalyzeAsync(files));

        var missing = files
            .Select(file => file.Path == FeatureFile ? (file.Path, file.Item2.Replace(IssueReceiptRoute, string.Empty, StringComparison.Ordinal)) : file)
            .ToArray();
        var diagnostic = Assert.Single(await AnalyzeAsync(missing));
        Assert.Contains("'IssueReceiptEndpoint' no está registrado en InvoicesFeature: agregá la línea que corresponde", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AGroupDeclaredByAPattern_IsSuggested()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueReceiptRoute && line != GetInvoiceRoute && line != IssueInvoiceRoute),
            declareInvoices: false,
            mapExtra: "if (Pick(api) is not { } health) return;",
            extraMembers: "private static RouteGroupBuilder? Pick(RouteGroupBuilder api) => api;"));

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Contains("(elegí el grupo según el prefijo que le toca a esta ruta: health o api)", diagnostic.GetMessage(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task TwoMapsCallableWithOnlyTheGroup_AskToKeepOne()
    {
        var files = Feature(AllRegistrations.Where(line => line != IssueReceiptRoute))
            .Select(file => file.Path.EndsWith("IssueReceiptEndpoint.cs", StringComparison.Ordinal)
                ? (file.Path, file.Source.Replace(
                    "public static void Map(IEndpointRouteBuilder invoices)",
                    "public static void Map(IEndpointRouteBuilder invoices, int order = 0)\n    {\n    }\n\n    public static void Map(IEndpointRouteBuilder invoices, string path = \"\")",
                    StringComparison.Ordinal))
                : file)
            .ToArray();

        var diagnostic = Assert.Single(await AnalyzeAsync(files));
        Assert.StartsWith("'IssueReceiptEndpoint' tiene más de un Map que se puede llamar solo con el grupo, y C# no puede elegir entre ellos: dejá uno solo y agregá", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AGroupDeclaredAsTheInterface_AsksToDeclareItAsRouteGroupBuilder()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueReceiptRoute && line != GetInvoiceRoute && line != IssueInvoiceRoute),
            declareInvoices: false,
            mapExtra: "IEndpointRouteBuilder health = api;"));

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Contains(".Map(api);\" como línea suelta del cuerpo de MapEndpoints", diagnostic.GetMessage(), StringComparison.Ordinal);
            Assert.Contains("(health está declarado como IEndpointRouteBuilder, que DUNE0011 no acepta en un Map de slice: si es el grupo de esta ruta, declaralo como RouteGroupBuilder y pasalo)", diagnostic.GetMessage(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task AMapWithOneParameterAndAnOverloadWithOptionals_IsNotAmbiguous()
    {
        var files = Feature(AllRegistrations.Where(line => line != IssueReceiptRoute))
            .Select(file => file.Path.EndsWith("IssueReceiptEndpoint.cs", StringComparison.Ordinal)
                ? (file.Path, file.Source.Replace(
                    "public static void Map(IEndpointRouteBuilder invoices)",
                    "public static void Map(IEndpointRouteBuilder invoices, string name = \"\")\n    {\n    }\n\n    public static void Map(IEndpointRouteBuilder invoices)",
                    StringComparison.Ordinal))
                : file)
            .ToArray();

        var diagnostic = Assert.Single(await AnalyzeAsync(files));
        Assert.StartsWith("'IssueReceiptEndpoint' no está registrado en InvoicesFeature", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMisplacedRouteWithAnInterfaceGroup_DoesNotKeepIt()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueReceiptRoute),
            mapExtra: "if (true) { IEndpointRouteBuilder probes = api; IssueReceipt.IssueReceiptEndpoint.Map(probes); }"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.DoesNotContain("Map(probes)", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("\"IssueReceipt.IssueReceiptEndpoint.Map(invoices);\" como línea suelta del cuerpo de MapEndpoints", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASliceNamedLikeAMemberOfTheFeature_GetsItsFullName()
    {
        var files = Feature(AllRegistrations)
            .Append(("backend/Features/Invoices/MapEndpoints/MapEndpointsEndpoint.cs", """
                using Microsoft.AspNetCore.Routing;
                namespace TemplateApp.Features.Invoices.MapEndpoints;
                internal static class MapEndpointsEndpoint
                {
                    public static void Map(IEndpointRouteBuilder invoices)
                    {
                    }
                }
                """))
            .ToArray();

        var diagnostic = Assert.Single(await AnalyzeAsync(files));
        Assert.Contains("\"global::TemplateApp.Features.Invoices.MapEndpoints.MapEndpointsEndpoint.Map(invoices);\" como línea suelta del cuerpo de MapEndpoints", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMisplacedRouteWithItsGroupBuiltInTheCall_AsksToExtractThatGroup()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueReceiptRoute),
            mapExtra: "if (true) { IssueReceipt.IssueReceiptEndpoint.Map(Group(api)); }",
            extraMembers: "private static RouteGroupBuilder Group(RouteGroupBuilder api) => api;"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("\"IssueReceipt.IssueReceiptEndpoint.Map(grupo);\" como línea suelta del cuerpo de MapEndpoints de backend/Features/Invoices/InvoicesFeature.cs (con el grupo que ya usa: declaralo antes en una línea suelta, \"RouteGroupBuilder grupo = Group(api);\")", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMisplacedRouteWhoseGroupUsesABlockVariable_AsksToMoveItToo()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueReceiptRoute),
            mapExtra: "if (true) { RouteGroupBuilder probes = api; IssueReceipt.IssueReceiptEndpoint.Map(Group(probes)); }",
            extraMembers: "private static RouteGroupBuilder Group(RouteGroupBuilder api) => api;"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("(con el grupo que ya usa: declaralo antes en una línea suelta, \"RouteGroupBuilder grupo = Group(probes);\"; antes, sacá también del bloque la declaración de probes, que esa expresión usa)", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASliceNamedLikeAnInheritedMember_GetsItsFullName()
    {
        var files = Feature(AllRegistrations)
            .Append(("backend/Features/Invoices/GetType/GetTypeEndpoint.cs", """
                using Microsoft.AspNetCore.Routing;
                namespace TemplateApp.Features.Invoices.GetType;
                internal static class GetTypeEndpoint
                {
                    public static void Map(IEndpointRouteBuilder invoices)
                    {
                    }
                }
                """))
            .ToArray();

        var diagnostic = Assert.Single(await AnalyzeAsync(files));
        Assert.Contains("\"global::TemplateApp.Features.Invoices.GetType.GetTypeEndpoint.Map(invoices);\"", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MovingARegistration_KeepsTheTransactionItHad()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler),
            servicesExtra: "if (true) { services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Eager); }"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("movelo a \"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Eager);\"", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("Atomic", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnExplicitImplementation_GetsLinesWithItsOwnParameterNames()
    {
        var files = Feature(Array.Empty<string>(), declareInvoices: false)
            .Select(file => file.Path == FeatureFile
                ? (file.Path, file.Source
                    .Replace("public void AddServices(IServices services)", "void IFeature.AddServices(IServices container)", StringComparison.Ordinal)
                    .Replace("public void MapEndpoints(RouteGroupBuilder api)", "void IFeature.MapEndpoints(RouteGroupBuilder root)", StringComparison.Ordinal)
                    .Replace("public void MapInternalEndpoints(RouteGroupBuilder internalApi)", "private void Unused(RouteGroupBuilder internalApi)", StringComparison.Ordinal))
                : file)
            .ToArray();

        var diagnostics = await AnalyzeAsync(files);

        Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().Contains("\"container.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.<Clase>);\"", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().Contains("\"IssueInvoice.IssueInvoiceEndpoint.Map(root);\" como línea suelta del cuerpo de MapEndpoints", StringComparison.Ordinal)
            && diagnostic.GetMessage().Contains("\"IssueInvoice.IssueInvoiceEndpoint.Map(internalApi);\" en MapInternalEndpoints (declarando public void MapInternalEndpoints(RouteGroupBuilder internalApi) en InvoicesFeature)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARegistrationInAMethodMarkedGeneratedCode_DoesNotCount()
    {
        var files = Feature(AllRegistrations)
            .Select(file => file.Path == FeatureFile
                ? (file.Path, file.Source.Replace("    public void AddServices(", "    [System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1\")]\n    public void AddServices(", StringComparison.Ordinal))
                : file)
            .ToArray();

        var diagnostics = await AnalyzeAsync(files);

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Contains("Handler' se registra fuera de una línea suelta", diagnostic.GetMessage(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task APublicMapWithTheWrongSignature_DoesNotHideAPrivateOne()
    {
        var files = Feature(AllRegistrations.Where(line => line != IssueReceiptRoute))
            .Select(file => file.Path.EndsWith("IssueReceiptEndpoint.cs", StringComparison.Ordinal)
                ? (file.Path, file.Source.Replace(
                    "public static void Map(IEndpointRouteBuilder invoices)",
                    "public static void Map(string invoices)\n    {\n    }\n\n    private static void Map(IEndpointRouteBuilder invoices)",
                    StringComparison.Ordinal))
                : file)
            .ToArray();

        var diagnostic = Assert.Single(await AnalyzeAsync(files));
        Assert.Contains("'IssueReceiptEndpoint' tiene su Map(IEndpointRouteBuilder) inaccesible desde InvoicesFeature: hacelo public o internal y agregá", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AConditionalMap_DoesNotCount()
    {
        var files = Feature(AllRegistrations.Where(line => line != IssueReceiptRoute))
            .Select(file => file.Path.EndsWith("IssueReceiptEndpoint.cs", StringComparison.Ordinal)
                ? (file.Path, file.Source.Replace(
                    "    public static void Map(",
                    "    [System.Diagnostics.Conditional(\"NEVER_DEFINED\")]\n    public static void Map(",
                    StringComparison.Ordinal))
                : file)
            .ToArray();

        var diagnostic = Assert.Single(await AnalyzeAsync(files));
        Assert.Contains("'IssueReceiptEndpoint' tiene su Map(IEndpointRouteBuilder) marcado con [Conditional], y según cómo se compile el compilador puede omitir la llamada: sacale el atributo y agregá la línea que corresponde (Dune no sabe si la ruta es pública o interna): si es pública, \"IssueReceipt.IssueReceiptEndpoint.Map(invoices);\"", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReplacingAConstant_NamesTheUsingsItNeeds()
    {
        var files = Feature(
                AllRegistrations.Where(line => !line.StartsWith("services.", StringComparison.Ordinal))
                    .Append("const Mode eager = Mode.Eager;")
                    .Append("services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(eager);")
                    .Append("services.AddMediatorHandler<GetInvoice.GetInvoiceQuery.Handler>(Mode.None);")
                    .Append("services.AddMediatorHandler<SyncInvoice.SyncInvoiceCommand.Handler>(Mode.Atomic);"),
                messagingUsings: false)
            .Select(file => file.Path == FeatureFile
                ? (file.Path, "using TemplateApp.Infrastructure.Messaging;\nusing Mode = TemplateApp.Infrastructure.Messaging.Mediator.MediatorTransaction;\n" + file.Source)
                : file)
            .ToArray();

        var diagnostics = await AnalyzeAsync(files);

        var eager = Assert.Single(diagnostics);
        Assert.Contains("reemplazá esa línea de AddServices por \"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Eager);\" (con \"using TemplateApp.Infrastructure.Messaging.Mediator;\" arriba del archivo)", eager.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEndpointWithAPrivateMap_SaysToMakeItCallable()
    {
        var files = Feature(AllRegistrations.Where(line => line != IssueReceiptRoute))
            .Select(file => file.Path.EndsWith("IssueReceiptEndpoint.cs", StringComparison.Ordinal)
                ? (file.Path, file.Source.Replace("public static void Map(", "private static void Map(", StringComparison.Ordinal))
                : file)
            .ToArray();

        var diagnostic = Assert.Single(await AnalyzeAsync(files));
        Assert.Contains("'IssueReceiptEndpoint' tiene su Map(IEndpointRouteBuilder) inaccesible desde InvoicesFeature: hacelo public o internal y agregá la línea que corresponde (Dune no sabe si la ruta es pública o interna): si es pública, \"IssueReceipt.IssueReceiptEndpoint.Map(invoices);\"", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("backend/Features/Billing/BillingFeature.cs", "TemplateApp.Features.Billing", "BillingFeature")]
    [InlineData("backend/Features/Invoices/IssueInvoice/IssueInvoiceRegistration.cs", "TemplateApp.Features.Invoices.IssueInvoice", "IssueInvoiceRegistration")]
    [InlineData("backend/Infrastructure/Hosting/Registrations.cs", "TemplateApp.Infrastructure.Hosting", "Registrations")]
    public async Task ARegistrationOutsideItsFeatureFile_DoesNotCount(string path, string ns, string type)
    {
        var diagnostics = await AnalyzeAsync(
            Feature(AllRegistrations.Where(line => line != IssueInvoiceHandler && line != IssueInvoiceRoute))
                .Append((path, $$"""
                    using Microsoft.AspNetCore.Routing;
                    using TemplateApp.Infrastructure.Hosting;
                    using TemplateApp.Infrastructure.Messaging;
                    using TemplateApp.Infrastructure.Messaging.Mediator;
                    namespace {{ns}};
                    internal static class {{type}}
                    {
                        public static void Register(IServices services, RouteGroupBuilder invoices)
                        {
                            services.AddMediatorHandler<TemplateApp.Features.Invoices.IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Atomic);
                            TemplateApp.Features.Invoices.IssueInvoice.IssueInvoiceEndpoint.Map(invoices);
                        }
                    }
                    """))
                .ToArray());

        Assert.Equal(2, diagnostics.Length);
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().StartsWith("'IssueInvoiceEndpoint' se registra fuera de una línea suelta de MapEndpoints o MapInternalEndpoints de backend/Features/Invoices/InvoicesFeature.cs (en otro archivo", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().StartsWith("'IssueInvoiceCommand.Handler' se registra fuera de una línea suelta de AddServices", StringComparison.Ordinal)
            && diagnostic.GetMessage().Contains("movelo a \"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Atomic);\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnEndpointWithoutMap_Fails_AndSaysToDeclareIt()
    {
        var files = Feature(AllRegistrations.Where(line => line != IssueReceiptRoute))
            .Select(file => file.Path.EndsWith("IssueReceiptEndpoint.cs", StringComparison.Ordinal)
                ? (file.Path, """
                    namespace TemplateApp.Features.Invoices.IssueReceipt;
                    internal static class IssueReceiptEndpoint
                    {
                    }
                    """)
                : file)
            .ToArray();

        var diagnostic = Assert.Single(await AnalyzeAsync(files));
        Assert.Contains("'IssueReceiptEndpoint' no tiene un método static void Map(IEndpointRouteBuilder grupo) y InvoicesFeature no lo puede registrar: declaralo y agregá la línea que corresponde (Dune no sabe si la ruta es pública o interna): si es pública, \"IssueReceipt.IssueReceiptEndpoint.Map(invoices);\"", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheTestsProject_IsNotChecked()
    {
        var diagnostics = await AnalyzerHost.AnalyzeProjectAsync(
            "TemplateApp.Tests",
            ImmutableDictionary<string, string>.Empty.Add(HostBoundaryAnalyzer.ProjectPathOption, "backend/Tests/"),
            Feature(Array.Empty<string>()),
            Array.Empty<MetadataReference>(),
            AnalyzerHost.Only<SliceRegistrationAnalyzer>());

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task WithoutRegistrations_EverySliceFails_OncePerMissingLine()
    {
        var diagnostics = await AnalyzeAsync(Feature(Array.Empty<string>()));

        Assert.Equal(
            new[]
            {
                "'GetInvoiceEndpoint'",
                "'GetInvoiceQuery.Handler'",
                "'IssueInvoiceCommand.Handler'",
                "'IssueInvoiceEndpoint'",
                "'IssueReceiptEndpoint'",
                "'SyncInvoiceCommand.Handler'",
                "'SyncInvoiceEndpoint'",
            },
            diagnostics.Select(diagnostic => diagnostic.GetMessage().Split(' ')[0]).OrderBy(subject => subject, StringComparer.Ordinal));
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().Contains("\"IssueInvoice.IssueInvoiceEndpoint.Map(invoices);\" como línea suelta del cuerpo de MapEndpoints", StringComparison.Ordinal));
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.GetMessage().Contains("arriba del archivo", StringComparison.Ordinal));
    }

    private static (string Path, string Source)[] Feature(
        IEnumerable<string> registrations,
        string attribute = "",
        string helper = "",
        bool callHelper = true,
        string servicesExtra = "",
        string mapExtra = "",
        bool messagingUsings = true,
        string extraMembers = "",
        bool declareInvoices = true,
        string internalExtra = "",
        bool declareOther = false)
    {
        var lines = registrations.ToList();
        string Body(params string[] prefixes) =>
            string.Join("\n", lines.Where(line => prefixes.Any(prefix => line.StartsWith(prefix, StringComparison.Ordinal))).Select(line => "        " + line));
        var helperMethod = helper.Length == 0
            ? string.Empty
            : $$"""

                private static void AddHelpers(IServices services)
                {
                    {{helper}}
                }
            """;
        var helperCall = helper.Length == 0 || !callHelper ? string.Empty : "        AddHelpers(services);";
        var usings = messagingUsings ? "using TemplateApp.Infrastructure.Messaging;\nusing TemplateApp.Infrastructure.Messaging.Mediator;" : string.Empty;

        return new[]
        {
            ("backend/Infrastructure/Platform.cs", Platform),
            (ExemptionFixture.Path, ExemptionFixture.Source),
            ("backend/Features/Invoices/IssueInvoice/IssueInvoiceEndpoint.cs", Endpoint("IssueInvoice", "invoices")),
            ("backend/Features/Invoices/IssueInvoice/IssueInvoiceCommand.cs", Message("IssueInvoice", "IssueInvoiceCommand")),
            ("backend/Features/Invoices/IssueInvoice/IssueInvoiceCommandHandler.cs", Handler("IssueInvoice", "IssueInvoiceCommand")),
            ("backend/Features/Invoices/GetInvoice/GetInvoiceEndpoint.cs", Endpoint("GetInvoice", "invoices")),
            ("backend/Features/Invoices/GetInvoice/GetInvoiceQuery.cs", Message("GetInvoice", "GetInvoiceQuery")),
            ("backend/Features/Invoices/GetInvoice/GetInvoiceQueryHandler.cs", Handler("GetInvoice", "GetInvoiceQuery")),
            ("backend/Features/Invoices/SyncInvoice/SyncInvoiceEndpoint.cs", Endpoint("SyncInvoice", "internalApi")),
            ("backend/Features/Invoices/SyncInvoice/SyncInvoiceCommand.cs", Message("SyncInvoice", "SyncInvoiceCommand")),
            ("backend/Features/Invoices/SyncInvoice/SyncInvoiceCommandHandler.cs", Handler("SyncInvoice", "SyncInvoiceCommand")),
            ("backend/Features/Invoices/IssueReceipt/IssueReceiptEndpoint.cs", """
                using Microsoft.AspNetCore.Routing;
                using TemplateApp.Shared.Architecture;
                namespace TemplateApp.Features.Invoices.IssueReceipt;
                [DuneExemption(DuneCheck.MediatorEndpoint, "Solo escribe una cookie: no hay caso de uso que despachar.")]
                internal static class IssueReceiptEndpoint
                {
                    public static void Map(IEndpointRouteBuilder invoices)
                    {
                    }
                }
                """),
            (FeatureFile, $$"""
                using Microsoft.AspNetCore.Routing;
                using TemplateApp.Infrastructure.Hosting;
                {{usings}}
                using TemplateApp.Shared.Architecture;
                namespace TemplateApp.Features.Invoices;
                {{attribute}}
                internal sealed class InvoicesFeature : IFeature
                {
                    public void AddServices(IServices services)
                    {
                {{Body("services.", "var ", "const ")}}
                {{helperCall}}
                        {{servicesExtra}}
                    }

                    public void MapEndpoints(RouteGroupBuilder api)
                    {
                        {{(declareInvoices ? "RouteGroupBuilder invoices = api;" : string.Empty)}}
                        {{(declareOther ? "RouteGroupBuilder other = api;" : string.Empty)}}
                {{Body("IssueInvoice.", "GetInvoice.", "IssueReceipt.")}}
                        {{mapExtra}}
                    }

                    public void MapInternalEndpoints(RouteGroupBuilder internalApi)
                    {
                        {{internalExtra}}
                {{Body("SyncInvoice.")}}
                    }
                {{helperMethod}}
                    {{extraMembers}}
                }
                """),
        };
    }

    private static string Endpoint(string slice, string group) => $$"""
        using Microsoft.AspNetCore.Routing;
        namespace TemplateApp.Features.Invoices.{{slice}};
        internal static class {{slice}}Endpoint
        {
            public static void Map(IEndpointRouteBuilder {{group}})
            {
            }
        }
        """;

    private static string Message(string slice, string message) => $$"""
        namespace TemplateApp.Features.Invoices.{{slice}};
        internal sealed partial record {{message}}(string Number);
        """;

    private static string Handler(string slice, string message) => $$"""
        namespace TemplateApp.Features.Invoices.{{slice}};
        internal sealed partial record {{message}}
        {
            public sealed class Handler
            {
                public int Handle({{message}} message) => message.Number.Length;
            }
        }
        """;

    private static Task<ImmutableArray<Diagnostic>> AnalyzeAsync(params (string Path, string Source)[] files) =>
        AnalyzerHost.AnalyzeAsync(new List<(string, string)>(files), AnalyzerHost.Only<SliceRegistrationAnalyzer>());
}
