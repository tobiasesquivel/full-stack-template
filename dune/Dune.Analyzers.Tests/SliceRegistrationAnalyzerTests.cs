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
    [InlineData(IssueInvoiceRoute, "backend/Features/Invoices/IssueInvoice/IssueInvoiceEndpoint.cs", "'IssueInvoiceEndpoint' no está registrado en InvoicesFeature: agregá \"IssueInvoice.IssueInvoiceEndpoint.Map(invoices);\" en MapEndpoints de backend/Features/Invoices/InvoicesFeature.cs, o \"IssueInvoice.IssueInvoiceEndpoint.Map(internalApi);\" en MapInternalEndpoints si la ruta es interna")]
    [InlineData(GetInvoiceRoute, "backend/Features/Invoices/GetInvoice/GetInvoiceEndpoint.cs", "\"GetInvoice.GetInvoiceEndpoint.Map(invoices);\" en MapEndpoints de backend/Features/Invoices/InvoicesFeature.cs")]
    [InlineData(SyncInvoiceRoute, "backend/Features/Invoices/SyncInvoice/SyncInvoiceEndpoint.cs", "\"SyncInvoice.SyncInvoiceEndpoint.Map(internalApi);\" en MapInternalEndpoints si la ruta es interna")]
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
    [InlineData(IssueInvoiceHandler, "backend/Features/Invoices/IssueInvoice/IssueInvoiceCommandHandler.cs", "'IssueInvoiceCommand.Handler' no está registrado en el mediator: agregá \"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Atomic);\" en AddServices de backend/Features/Invoices/InvoicesFeature.cs; usá MediatorTransaction.Eager si el handler necesita la transacción de EF del outbox de Wolverine (arranca una saga), o MediatorTransaction.None si una escritura tiene que quedar aunque responda un error")]
    [InlineData(GetInvoiceHandler, "backend/Features/Invoices/GetInvoice/GetInvoiceQueryHandler.cs", "'GetInvoiceQuery.Handler' no está registrado en el mediator: agregá \"services.AddMediatorHandler<GetInvoice.GetInvoiceQuery.Handler>(MediatorTransaction.None);\" en AddServices de backend/Features/Invoices/InvoicesFeature.cs; sin esa línea")]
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
        Assert.Contains("'IssueReceiptEndpoint' no está registrado en InvoicesFeature: agregá \"IssueReceipt.IssueReceiptEndpoint.Map(invoices);\"", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Equal("backend/Features/Invoices/IssueReceipt/IssueReceiptEndpoint.cs", diagnostic.Location.SourceTree!.FilePath);
    }

    [Fact]
    public async Task ACommandOfAFeatureThatOwnsItsTransaction_SuggestsNone()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler),
            attribute: "[DuneExemption(DuneCheck.TransactionOwner, \"Corre en su propio proceso.\")]"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("\"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.None);\" en AddServices de backend/Features/Invoices/InvoicesFeature.cs (InvoicesFeature maneja su transacción: DuneCheck.TransactionOwner)", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHandlerRegisteredWithoutAWrittenTransaction_Fails()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler)
                .Append("var transaction = MediatorTransaction.Atomic;")
                .Append("services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(transaction);")));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("'IssueInvoiceCommand.Handler' se registra en InvoicesFeature sin la clase de transacción escrita, y DUNE0022 y DUNE0029 la leen de esa línea: cambiala por \"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.<Clase>);\" en AddServices de backend/Features/Invoices/InvoicesFeature.cs, con la clase que ya usaba (None, Atomic o Eager)", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHandlerRegisteredWithAConstant_KeepsItsTransactionInTheLineToWrite()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler)
                .Append("const MediatorTransaction transaction = MediatorTransaction.Eager;")
                .Append("services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(transaction);")));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Contains("cambiala por \"services.AddMediatorHandler<IssueInvoice.IssueInvoiceCommand.Handler>(MediatorTransaction.Eager);\" en AddServices de backend/Features/Invoices/InvoicesFeature.cs", diagnostic.GetMessage(), StringComparison.Ordinal);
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
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().StartsWith("'IssueInvoiceEndpoint' no está registrado", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().StartsWith("'IssueInvoiceCommand.Handler' no está registrado", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARegistrationInAHelperNobodyCalls_DoesNotCount()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler),
            helper: IssueInvoiceHandler,
            callHelper: false));

        var diagnostic = Assert.Single(diagnostics);
        Assert.StartsWith("'IssueInvoiceCommand.Handler' no está registrado en el mediator", diagnostic.GetMessage(), StringComparison.Ordinal);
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
        Assert.Contains("\"GetInvoice.GetInvoiceEndpoint.Map(invoices);\" en MapEndpoints", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutSiblingRoutes_TheSuggestedGroup_IsTheDeclaredOne()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != GetInvoiceRoute && line != IssueInvoiceRoute && line != IssueReceiptRoute)));

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Contains(".Map(invoices);\" en MapEndpoints", diagnostic.GetMessage(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheFirstHandlerOfAFeature_NamesTheUsingsItNeeds()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => !line.StartsWith("services.", StringComparison.Ordinal)),
            messagingUsings: false));

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Contains(
            "en AddServices de backend/Features/Invoices/InvoicesFeature.cs (con \"using TemplateApp.Infrastructure.Messaging;\" y \"using TemplateApp.Infrastructure.Messaging.Mediator;\" arriba del archivo)",
            diagnostic.GetMessage(),
            StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARegistrationInAPrivateHelperOfTheFeatureFile_Counts()
    {
        var diagnostics = await AnalyzeAsync(Feature(
            AllRegistrations.Where(line => line != IssueInvoiceHandler),
            helper: IssueInvoiceHandler));

        Assert.Empty(diagnostics);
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
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().StartsWith("'IssueInvoiceEndpoint' no está registrado en InvoicesFeature", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().StartsWith("'IssueInvoiceCommand.Handler' no está registrado en el mediator", StringComparison.Ordinal));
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
        Assert.Contains("'IssueReceiptEndpoint' no tiene un método public static void Map(IEndpointRouteBuilder grupo) y InvoicesFeature no lo puede registrar: declaralo y agregá \"IssueReceipt.IssueReceiptEndpoint.Map(invoices);\"", diagnostic.GetMessage(), StringComparison.Ordinal);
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
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().Contains("\"IssueInvoice.IssueInvoiceEndpoint.Map(invoices);\" en MapEndpoints", StringComparison.Ordinal));
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.GetMessage().Contains("arriba del archivo", StringComparison.Ordinal));
    }

    private static (string Path, string Source)[] Feature(
        IEnumerable<string> registrations,
        string attribute = "",
        string helper = "",
        bool callHelper = true,
        string servicesExtra = "",
        string mapExtra = "",
        bool messagingUsings = true)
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
                        RouteGroupBuilder invoices = api;
                {{Body("IssueInvoice.", "GetInvoice.", "IssueReceipt.")}}
                        {{mapExtra}}
                    }

                    public void MapInternalEndpoints(RouteGroupBuilder internalApi)
                    {
                {{Body("SyncInvoice.")}}
                    }
                {{helperMethod}}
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
