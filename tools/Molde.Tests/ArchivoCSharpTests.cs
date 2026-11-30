using Xunit;

namespace Molde.Tests;

public sealed class ArchivoCSharpTests
{
    private const string Feature = """
        using FluentValidation;
        using Acme.Shop.Infrastructure.Hosting;

        namespace Acme.Shop.Features.Invoices;

        internal sealed class InvoicesFeature : IFeature
        {
            public void AddServices(IServiceCollection services)
            {
                services.AddScoped<Texto>(_ => new Texto("}{ \" '}'"));
            }

            public void MapEndpoints(RouteGroupBuilder api)
            {
                RouteGroupBuilder invoices = api.MapGroup("/invoices").RequireAuthorization();
            }
        }
        """;

    [Fact]
    public void InsertarAlFinalDelMetodo_AgregaLaLineaAntesDeLaLlaveQueCierraElMetodo()
    {
        string nuevo = ArchivoCSharp.InsertarAlFinalDelMetodo(Feature, ArchivoCSharp.AddServices, "services.AddScoped<Otro>();", "InvoicesFeature.cs");

        Assert.Contains("""
                    services.AddScoped<Texto>(_ => new Texto("}{ \" '}'"));
                    services.AddScoped<Otro>();
                }

                public void MapEndpoints
            """, nuevo, StringComparison.Ordinal);
    }

    [Fact]
    public void InsertarAlFinalDelMetodo_NoDuplicaUnaLineaQueYaEsta()
    {
        string una = ArchivoCSharp.InsertarAlFinalDelMetodo(Feature, ArchivoCSharp.AddServices, "services.AddScoped<Otro>();", "InvoicesFeature.cs");
        string dos = ArchivoCSharp.InsertarAlFinalDelMetodo(una, ArchivoCSharp.AddServices, "services.AddScoped<Otro>();", "InvoicesFeature.cs");

        Assert.Equal(una, dos);
    }

    [Fact]
    public void InsertarAlFinalDelMetodo_SinElMetodo_FallaConLaLineaParaPegar()
    {
        string sinMetodo = Feature.Replace("public void AddServices(IServiceCollection services)", "public void Registrar(IServiceCollection services)", StringComparison.Ordinal);

        MoldeException error = Assert.Throws<MoldeException>(() =>
            ArchivoCSharp.InsertarAlFinalDelMetodo(sinMetodo, ArchivoCSharp.AddServices, "services.AddScoped<Otro>();", "InvoicesFeature.cs"));

        Assert.Contains("InvoicesFeature.cs", error.Message, StringComparison.Ordinal);
        Assert.Contains("services.AddScoped<Otro>();", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InsertarAlFinalDelMetodo_ConCuerpoDeExpresion_FallaConLaLineaParaPegar()
    {
        string expresion = """
            internal sealed class InvoicesFeature : IFeature
            {
                public void AddServices(IServiceCollection services) => services.AddScoped<Texto>();
            }
            """;

        MoldeException error = Assert.Throws<MoldeException>(() =>
            ArchivoCSharp.InsertarAlFinalDelMetodo(expresion, ArchivoCSharp.AddServices, "services.AddScoped<Otro>();", "InvoicesFeature.cs"));

        Assert.Contains("services.AddScoped<Otro>();", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AgregarUsing_LoPoneEnOrdenYNoLoRepite()
    {
        string ordenado = Feature.Replace("using FluentValidation;\nusing Acme.Shop.Infrastructure.Hosting;", "using Acme.Shop.Infrastructure.Hosting;\nusing FluentValidation;", StringComparison.Ordinal);

        string nuevo = ArchivoCSharp.AgregarUsing(ordenado, "Acme.Shop.Features.Invoices.Persistence");

        Assert.StartsWith("""
            using Acme.Shop.Features.Invoices.Persistence;
            using Acme.Shop.Infrastructure.Hosting;
            using FluentValidation;

            namespace
            """, nuevo, StringComparison.Ordinal);
        Assert.Equal(nuevo, ArchivoCSharp.AgregarUsing(nuevo, "Acme.Shop.Features.Invoices.Persistence"));
    }

    [Fact]
    public void InsertarAlFinalDelMetodo_DejaUnaLineaEnBlancoDespuesDelGrupo()
    {
        string nuevo = ArchivoCSharp.InsertarAlFinalDelMetodo(Feature, ArchivoCSharp.MapEndpoints, "CreateInvoice.CreateInvoiceEndpoint.Map(invoices);", "InvoicesFeature.cs", ".MapGroup(");
        string otra = ArchivoCSharp.InsertarAlFinalDelMetodo(nuevo, ArchivoCSharp.MapEndpoints, "GetInvoice.GetInvoiceEndpoint.Map(invoices);", "InvoicesFeature.cs", ".MapGroup(");

        Assert.Contains("""
                    RouteGroupBuilder invoices = api.MapGroup("/invoices").RequireAuthorization();

                    CreateInvoice.CreateInvoiceEndpoint.Map(invoices);
                    GetInvoice.GetInvoiceEndpoint.Map(invoices);
                }
            """, otra, StringComparison.Ordinal);
    }

    [Fact]
    public void BloqueDeUsings_PoneSystemPrimeroYDespuesOrdenAlfabetico()
    {
        string bloque = ArchivoCSharp.BloqueDeUsings(["Acme.Shop.Infrastructure.Messaging", "System.Text", "Microsoft.EntityFrameworkCore.Storage", "Acme.Shop.Features.Orders.Persistence"]);

        Assert.Equal("""
            using System.Text;
            using Acme.Shop.Features.Orders.Persistence;
            using Acme.Shop.Infrastructure.Messaging;
            using Microsoft.EntityFrameworkCore.Storage;
            """, bloque);
    }

    [Fact]
    public void GrupoDeRutas_DevuelveLaVariableElPrefijoYSiPideSesion()
    {
        string publico = Feature.Replace(".RequireAuthorization()", string.Empty, StringComparison.Ordinal);

        string anonimo = Feature.Replace(".RequireAuthorization()", ".AllowAnonymous()", StringComparison.Ordinal);

        Assert.Equal(("invoices", "/invoices", true, false), ArchivoCSharp.GrupoDeRutas(Feature, "InvoicesFeature.cs"));
        Assert.Equal(("invoices", "/invoices", false, false), ArchivoCSharp.GrupoDeRutas(publico, "InvoicesFeature.cs"));
        Assert.Equal(("invoices", "/invoices", false, true), ArchivoCSharp.GrupoDeRutas(anonimo, "InvoicesFeature.cs"));
    }

    [Fact]
    public void InsertarAlFinalDelMetodo_EncuentraElMetodoConOtroNombreDeParametro()
    {
        string contexto = """
            internal sealed class AuthDbContext : DbContext
            {
                protected override void OnModelCreating(ModelBuilder builder)
                {
                    builder.HasDefaultSchema(Schema);
                }
            }
            """;

        Assert.Equal("builder", ArchivoCSharp.Parametro(contexto, ArchivoCSharp.OnModelCreating, "AuthDbContext.cs"));
        Assert.Contains(
            "        builder.MapInbox();\n    }",
            ArchivoCSharp.InsertarAlFinalDelMetodo(contexto, ArchivoCSharp.OnModelCreating, "builder.MapInbox();", "AuthDbContext.cs"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void GrupoDeRutas_SinGrupo_FallaYDiceQueBusca()
    {
        string sinGrupo = Feature.Replace("RouteGroupBuilder invoices = api.MapGroup(\"/invoices\").RequireAuthorization();", string.Empty, StringComparison.Ordinal);

        MoldeException error = Assert.Throws<MoldeException>(() => ArchivoCSharp.GrupoDeRutas(sinGrupo, "InvoicesFeature.cs"));

        Assert.Contains("MapGroup", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InsertarAntesDe_SinElAncla_FallaConLaLineaParaPegar()
    {
        MoldeException error = Assert.Throws<MoldeException>(() =>
            ArchivoCSharp.InsertarAntesDe("internal static class InvoicesEvents\n{\n}\n", "public const int Version", "public const string Paid = \"invoices.paid\";", "InvoicesEvents.cs"));

        Assert.Contains("public const string Paid", error.Message, StringComparison.Ordinal);
    }
}
