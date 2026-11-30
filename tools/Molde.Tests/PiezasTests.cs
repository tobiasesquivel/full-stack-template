using Xunit;

namespace Molde.Tests;

public sealed class PiezasTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"molde-{Guid.NewGuid():N}");
    private readonly Proyecto _proyecto;

    public PiezasTests()
    {
        Directory.CreateDirectory(Path.Combine(_raiz, "backend", "Hosts", "Monolith"));
        File.WriteAllText(Path.Combine(_raiz, "backend", "Hosts", "Monolith", "Acme.Shop.csproj"), "<Project />");
        _proyecto = Proyecto.Encontrar(Path.Combine(_raiz, "backend"));
    }

    [Fact]
    public void Feature_ConDueño_TraeEntidadPermisosYParticipanteDelCierre()
    {
        Resultado resultado = Planear("feature", "Invoices", "--con-dueño");

        Assert.Equal(
            [
                "backend/Features/Invoices/InvoicesFeature.cs",
                "backend/Features/Invoices/Persistence/InvoicesDbContext.cs",
                "backend/Features/Invoices/Domain/Invoice.cs",
                "backend/Features/Invoices/Persistence/InvoiceConfiguration.cs",
                "backend/Features/Invoices/Access/InvoicesPermissions.cs",
                "backend/Features/Invoices/DeleteOwnedInvoices/DeleteOwnedInvoices.cs",
                "backend/Features/Invoices/ListInvoices/ListInvoicesQuery.cs",
                "backend/Features/Invoices/ListInvoices/ListInvoicesQueryHandler.cs",
                "backend/Features/Invoices/ListInvoices/ListInvoicesQueryValidator.cs",
                "backend/Features/Invoices/ListInvoices/ListInvoicesEndpoint.cs",
                "backend/Features/Invoices/ListInvoices/ListInvoicesResponse.cs",
                "backend/Features/Invoices/ListInvoices/ListInvoicesTests.cs",
            ],
            resultado.Plan.Rutas.Select(_proyecto.Relativa));
        Assert.Contains("services.AddScoped<IAccountClosureParticipant, DeleteOwnedInvoices.DeleteOwnedInvoices>();", Leer(resultado, "InvoicesFeature.cs"), StringComparison.Ordinal);
        Assert.Contains("builder.ErasedWithOwner(e => e.OwnerId);", Leer(resultado, "InvoiceConfiguration.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(resultado.Plan.Rutas, r => r.Contains("Contracts", StringComparison.Ordinal));
        Assert.Equal([new Migracion("Invoices", "InitialCreate", Inicial: true)], resultado.Migraciones);
    }

    [Fact]
    public void Feature_SinDueño_NoTraeEntidadNiPermisos()
    {
        Resultado resultado = Planear("feature", "Invoices");

        Assert.Equal(8, resultado.Plan.Rutas.Count);
        Assert.Contains("ListInvoices.ListInvoicesEndpoint.Map(invoices);", Leer(resultado, "InvoicesFeature.cs"), StringComparison.Ordinal);
        Assert.Contains("\"api/v1/invoices\"", Leer(resultado, "ListInvoicesTests.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("IAccountClosureParticipant", Leer(resultado, "InvoicesFeature.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Comando_CreaLaSliceYLaRegistraEnSuFeature()
    {
        Escribir(Planear("feature", "Invoices"));

        Resultado resultado = Planear("comando", "CreateInvoice", "--feature", "Invoices");

        string feature = Leer(resultado, "InvoicesFeature.cs");
        Assert.Contains("services.AddMediatorHandler<CreateInvoice.CreateInvoiceCommand.Handler>(MediatorTransaction.Atomic);", feature, StringComparison.Ordinal);
        Assert.Contains("services.AddSingleton<IValidator<CreateInvoice.CreateInvoiceCommand>, CreateInvoice.CreateInvoiceCommandValidator>();", feature, StringComparison.Ordinal);
        Assert.Contains("CreateInvoice.CreateInvoiceEndpoint.Map(invoices);", feature, StringComparison.Ordinal);
        Assert.Contains("using FluentValidation;", feature, StringComparison.Ordinal);
        Assert.Contains("\"api/v1/invoices/create-invoice\"", Leer(resultado, "CreateInvoiceTests.cs"), StringComparison.Ordinal);
        Assert.Contains("internal sealed partial record CreateInvoiceCommand", Leer(resultado, "CreateInvoiceCommandHandler.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Comando_QueYaExiste_FallaSinEscribirNada()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("comando", "CreateInvoice", "--feature", "Invoices"));
        string antes = File.ReadAllText(_proyecto.ArchivoDeFeature("Invoices"));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("comando", "CreateInvoice", "--feature", "Invoices"));

        Assert.Contains("ya existe", error.Message, StringComparison.Ordinal);
        Assert.Equal(antes, File.ReadAllText(_proyecto.ArchivoDeFeature("Invoices")));
    }

    [Fact]
    public void Contract_SinElEvento_PideCorrerEventoPrimero()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("feature", "Payments"));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("contract", "InvoicePaid", "--feature", "Invoices", "--para", "Payments"));

        Assert.Contains("evento InvoicePaid --feature Invoices", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Contract_PublicaElInfoYGeneraElConsumidorEnLaOtraFeature()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("feature", "Payments"));
        Escribir(Planear("evento", "InvoicePaid", "--feature", "Invoices"));

        Resultado resultado = Planear("contract", "InvoicePaid", "--feature", "Invoices", "--para", "Payments");

        Assert.Contains("public sealed record InvoicePaidInfo", Leer(resultado, "InvoicePaidInfo.cs"), StringComparison.Ordinal);
        Assert.Contains(
            "services.AddIntegrationEventHandler<global::Acme.Shop.Features.Invoices.Contracts.InvoicePaidInfo, ApplyInvoicePaid.InvoicePaidConsumer>(InvoicesEvents.InvoicePaid, InvoicesEvents.Version, InvoicesEvents.Exchange, ApplyInvoicePaid.ApplyInvoicePaid.Consumer);",
            Leer(resultado, "PaymentsFeature.cs"),
            StringComparison.Ordinal);
        Assert.Contains("public const string InvoicePaid = \"invoices.invoice-paid\";", resultado.Plan.Leer(Path.Combine(_proyecto.Feature("Payments"), "MessageNames", "InvoicesEvents.cs")), StringComparison.Ordinal);
        Assert.Contains("modelBuilder.MapInbox();", Leer(resultado, "PaymentsDbContext.cs"), StringComparison.Ordinal);
        Assert.Contains("FROM \"payments\".\"InboxMessages\"", Leer(resultado, "ApplyInvoicePaidTests.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Consumidor_DeUnaFeatureDelMismoProceso_PideElContrato()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("feature", "Payments"));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("consumidor", "ApplyInvoicePaid", "--feature", "Payments", "--de", "Invoices", "--evento", "InvoicePaid"));

        Assert.Contains("--contract Invoices.InvoicePaid", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Query_EnUnGrupoSinSesion_PideSesionEnSuRuta()
    {
        Escribir(Planear("feature", "Invoices"));
        string feature = _proyecto.ArchivoDeFeature("Invoices");
        File.WriteAllText(feature, File.ReadAllText(feature).Replace(".RequireAuthorization()", string.Empty, StringComparison.Ordinal));

        Resultado resultado = Planear("query", "GetInvoiceReview", "--feature", "Invoices");

        Assert.Contains("MapGet(\"/get-invoice-review\", HandleAsync).RequireAuthorization();", Leer(resultado, "GetInvoiceReviewEndpoint.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Evento_EnUnaFeatureConSuExchange_LoReusaYUsaElParametroDelContexto()
    {
        Escribir(Planear("feature", "Invoices"));
        string nombres = Path.Combine(_proyecto.Feature("Invoices"), "MessageNames", "InvoicesEvents.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(nombres)!);
        File.WriteAllText(nombres, """
            namespace Acme.Shop.Features.Invoices.MessageNames;

            internal static class InvoicesEvents
            {
                public const string Exchange = "invoices.invoice-events";
                public const int Version = 1;
            }

            """);
        string contexto = _proyecto.ArchivoDeContexto("Invoices");
        File.WriteAllText(contexto, File.ReadAllText(contexto).Replace("ModelBuilder modelBuilder", "ModelBuilder builder", StringComparison.Ordinal).Replace("modelBuilder.", "builder.", StringComparison.Ordinal));

        Resultado resultado = Planear("evento", "InvoicePaid", "--feature", "Invoices");

        Assert.Contains("public const string InvoicePaid = \"invoices.invoice-paid\";", resultado.Plan.Leer(nombres), StringComparison.Ordinal);
        Assert.Contains("\"invoices.invoice-events\"", resultado.Plan.Leer(nombres), StringComparison.Ordinal);
        Assert.Contains("        builder.MapOutbox();", resultado.Plan.Leer(contexto), StringComparison.Ordinal);
    }

    [Fact]
    public void Consumidor_DeUnContratoQueYaTieneConsumidor_FallaSinEscribir()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("feature", "Payments"));
        Escribir(Planear("evento", "InvoicePaid", "--feature", "Invoices"));
        Escribir(Planear("contract", "InvoicePaid", "--feature", "Invoices", "--para", "Payments"));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("consumidor", "RecordInvoicePaid", "--feature", "Payments", "--contract", "Invoices.InvoicePaid"));

        Assert.Contains("Payments ya consume \"invoices.invoice-paid\"", error.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_proyecto.Feature("Payments"), "RecordInvoicePaid")));
    }

    [Fact]
    public void Consumidor_DeUnContratoQueUnaSagaYaRecibe_FallaSinEscribir()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("feature", "Payments"));
        Escribir(Planear("evento", "InvoicePaid", "--feature", "Invoices"));
        Escribir(Planear("contract", "InvoicePaid", "--feature", "Invoices", "--para", "Payments"));
        Escribir(Planear("feature", "Audits"));
        string payments = _proyecto.ArchivoDeFeature("Payments");
        File.WriteAllText(payments, File.ReadAllText(payments).Replace("services.AddIntegrationEventHandler<global::Acme.Shop.Features.Invoices.Contracts.InvoicePaidInfo, ApplyInvoicePaid.InvoicePaidConsumer>(", "services.AddSagaMessage<InvoicePaidInfo>(", StringComparison.Ordinal));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("consumidor", "RecordInvoicePaid", "--feature", "Audits", "--contract", "Invoices.InvoicePaid"));

        Assert.Contains("Payments ya consume", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Contract_GeneraUnTestQueArrancaEnElOutboxDeLaFeatureQuePublica()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("feature", "Payments"));
        Escribir(Planear("evento", "InvoicePaid", "--feature", "Invoices"));

        string test = Leer(Planear("contract", "InvoicePaid", "--feature", "Invoices", "--para", "Payments"), "ApplyInvoicePaidTests.cs");

        Assert.Contains("INSERT INTO \"invoices\".\"OutboxMessages\"", test, StringComparison.Ordinal);
        Assert.Contains("{InvoicesEvents.InvoicePaid}, {InvoicesEvents.Version}", test, StringComparison.Ordinal);
        Assert.Contains("await api.PublishOutboxAsync<InvoicesDbContext>();", test, StringComparison.Ordinal);
    }

    [Fact]
    public void Feature_ConNombreDePalabraReservada_RegistraSusRutasConArroba()
    {
        Resultado resultado = Planear("feature", "Params");

        Assert.Contains("RouteGroupBuilder @params = api.MapGroup(\"/params\")", Leer(resultado, "ParamsFeature.cs"), StringComparison.Ordinal);
        Assert.Contains("ListParams.ListParamsEndpoint.Map(@params);", Leer(resultado, "ParamsFeature.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Consumidor_DeUnContratoConElRegistroPartidoEnVariasLineas_FallaSinEscribir()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("feature", "Payments"));
        Escribir(Planear("evento", "InvoicePaid", "--feature", "Invoices"));
        Escribir(Planear("contract", "InvoicePaid", "--feature", "Invoices", "--para", "Payments"));
        Escribir(Planear("feature", "Audits"));
        string payments = _proyecto.ArchivoDeFeature("Payments");
        File.WriteAllText(payments, File.ReadAllText(payments).Replace(
            "services.AddIntegrationEventHandler<global::Acme.Shop.Features.Invoices.Contracts.InvoicePaidInfo, ApplyInvoicePaid.InvoicePaidConsumer>(InvoicesEvents.InvoicePaid, ",
            "services.AddSagaMessage<InvoicePaidInfo>(\n            InvoicesEvents.InvoicePaid,\n            ",
            StringComparison.Ordinal));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("consumidor", "RecordInvoicePaid", "--feature", "Audits", "--contract", "Invoices.InvoicePaid"));

        Assert.Contains("Payments ya consume", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Consumidor_DeUnContratoConHandlerGeneradoPorWolverine_FallaSinEscribir()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("feature", "Payments"));
        Escribir(Planear("evento", "InvoicePaid", "--feature", "Invoices"));
        Escribir(Planear("contract", "InvoicePaid", "--feature", "Invoices", "--para", "Payments", "--slice", "ApplyInvoicePaid"));
        string payments = _proyecto.ArchivoDeFeature("Payments");
        File.WriteAllText(payments, File.ReadAllText(payments).Replace("services.AddIntegrationEventHandler<", "Registrar<", StringComparison.Ordinal));
        string generado = Path.Combine(_proyecto.CarpetaDelMonolito, "Internal", "Generated", "WolverineHandlers");
        Directory.CreateDirectory(generado);
        File.WriteAllText(Path.Combine(generado, "InvoicePaidInfoHandler123.cs"), "var message = (Acme.Shop.Features.Invoices.Contracts.InvoicePaidInfo)context.Envelope.Message;");
        Escribir(Planear("feature", "Audits"));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("consumidor", "RecordInvoicePaid", "--feature", "Audits", "--contract", "Invoices.InvoicePaid"));

        Assert.Contains("InvoicePaidInfo ya tiene consumidor", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Feature_LlamadaApi_NoChocaConElParametroDeMapEndpoints()
    {
        string feature = Leer(Planear("feature", "Api"), "ApiFeature.cs");

        Assert.Contains("RouteGroupBuilder apiGroup = api.MapGroup(\"/api\")", feature, StringComparison.Ordinal);
        Assert.Contains("ListApi.ListApiEndpoint.Map(apiGroup);", feature, StringComparison.Ordinal);
    }

    [Fact]
    public void Consumidor_DeUnContratoRegistradoConArgumentosConNombre_FallaSinEscribir()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("feature", "Payments"));
        Escribir(Planear("evento", "InvoicePaid", "--feature", "Invoices"));
        Escribir(Planear("contract", "InvoicePaid", "--feature", "Invoices", "--para", "Payments"));
        Escribir(Planear("feature", "Audits"));
        string payments = _proyecto.ArchivoDeFeature("Payments");
        File.WriteAllText(payments, File.ReadAllText(payments).Replace(
            "services.AddIntegrationEventHandler<global::Acme.Shop.Features.Invoices.Contracts.InvoicePaidInfo, ApplyInvoicePaid.InvoicePaidConsumer>(InvoicesEvents.InvoicePaid, ",
            "services.AddIntegrationEventHandler<global::Acme.Shop.Features.Invoices.Contracts.InvoicePaidInfo, ApplyInvoicePaid.InvoicePaidConsumer>(name: InvoicesEvents.InvoicePaid, ",
            StringComparison.Ordinal));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("consumidor", "RecordInvoicePaid", "--feature", "Audits", "--contract", "Invoices.InvoicePaid"));

        Assert.Contains("Payments ya consume", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Contract_ConElMismoNombreDeClaseQueOtroYaConsumido_NoSeConfunde()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("feature", "Payments"));
        Escribir(Planear("evento", "InvoicePaid", "--feature", "Invoices"));
        string generado = Path.Combine(_proyecto.CarpetaDelMonolito, "Internal", "Generated", "WolverineHandlers");
        Directory.CreateDirectory(generado);
        File.WriteAllText(Path.Combine(generado, "InvoicePaidInfoHandler123.cs"), "var message = (Acme.Shop.Features.Legacy.Contracts.InvoicePaidInfo)context.Envelope.Message;");

        Resultado resultado = Planear("contract", "InvoicePaid", "--feature", "Invoices", "--para", "Payments");

        Assert.Contains(resultado.Plan.Rutas, r => r.EndsWith("ApplyInvoicePaid.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void Contract_CopiaLaVersionQuePublicaElEmisor()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("feature", "Payments"));
        Escribir(Planear("evento", "InvoicePaid", "--feature", "Invoices"));
        string nombres = Path.Combine(_proyecto.Feature("Invoices"), "MessageNames", "InvoicesEvents.cs");
        File.WriteAllText(nombres, File.ReadAllText(nombres).Replace("public const int Version = 1;", "public const int Version = 2;", StringComparison.Ordinal));

        Resultado resultado = Planear("contract", "InvoicePaid", "--feature", "Invoices", "--para", "Payments");

        Assert.Contains("public const int Version = 2;", resultado.Plan.Leer(Path.Combine(_proyecto.Feature("Payments"), "MessageNames", "InvoicesEvents.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void Query_ConLaRutaDeOtraSliceDeSuFeature_FallaSinEscribir()
    {
        Escribir(Planear("feature", "Invoices"));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("query", "InspectInvoices", "--feature", "Invoices", "--ruta", ""));

        Assert.Contains("ya mapea GET /invoices", error.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_proyecto.Feature("Invoices"), "InspectInvoices")));
    }

    [Fact]
    public void Contract_RegistraLaPublicacionConElTipoCalificado()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("feature", "Payments"));
        Escribir(Planear("evento", "InvoicePaid", "--feature", "Invoices"));

        string feature = Leer(Planear("contract", "InvoicePaid", "--feature", "Invoices", "--para", "Payments"), "InvoicesFeature.cs");

        Assert.Contains("services.AddIntegrationEventPublication<global::Acme.Shop.Features.Invoices.Contracts.InvoicePaidInfo>(", feature, StringComparison.Ordinal);
        Assert.Contains("services.AddEventHandler<global::Acme.Shop.Features.Invoices.Domain.Events.InvoicePaid, PublishInvoicePaid.InvoicePaidPublisher>();", feature, StringComparison.Ordinal);
        Assert.DoesNotContain("using Acme.Shop.Features.Invoices.Contracts;", feature, StringComparison.Ordinal);
    }

    [Fact]
    public void Comando_ConUnaRutaQueSoloCambiaMayusculasDeOtraEscritaAMano_FallaSinEscribir()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("comando", "CreateInvoice", "--feature", "Invoices"));
        string endpoint = Path.Combine(_proyecto.Feature("Invoices"), "CreateInvoice", "CreateInvoiceEndpoint.cs");
        File.WriteAllText(endpoint, File.ReadAllText(endpoint).Replace("MapPost(\"/create-invoice\"", "MapPost(\"/Create-Invoice\"", StringComparison.Ordinal));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("comando", "RegisterInvoice", "--feature", "Invoices", "--ruta", "/create-invoice"));

        Assert.Contains("ya mapea POST /invoices/Create-Invoice", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Query_ConUnaRutaLiteral_LaUsaEnSuTest()
    {
        Escribir(Planear("feature", "Invoices"));

        Resultado resultado = Planear("query", "GetPaidInvoices", "--feature", "Invoices", "--ruta", "/paid-2026");

        Assert.Contains("\"api/v1/invoices/paid-2026\"", Leer(resultado, "GetPaidInvoicesTests.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/{id:guid}")]
    [InlineData("/by-id/{id:int}")]
    [InlineData("/paid/{paid:bool}")]
    [InlineData("/Paid")]
    public void Query_ConParametrosOMayusculasEnLaRuta_FallaSinEscribir(string ruta)
    {
        Escribir(Planear("feature", "Invoices"));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("query", "GetInvoice", "--feature", "Invoices", "--ruta", ruta));

        Assert.Contains("segmentos literales", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(";\n        invoices.AllowAnonymous();")]
    [InlineData(";\n        invoices . AllowAnonymous ();")]
    [InlineData(".AllowAnonymous ();")]
    [InlineData(";\n        invoices.WithTags(\"Invoices\").AllowAnonymous();")]
    public void Query_EnUnGrupoQueSeVuelveAnonimo_FallaSinEscribir(string anonimo)
    {
        Escribir(Planear("feature", "Invoices"));
        string feature = _proyecto.ArchivoDeFeature("Invoices");
        File.WriteAllText(feature, File.ReadAllText(feature).Replace(".RequireAuthorization();", anonimo, StringComparison.Ordinal));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("query", "GetInvoiceStatus", "--feature", "Invoices"));

        Assert.Contains("es anónimo", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Tasks", "System.Threading.Tasks.Task")]
    [InlineData("Files", "System.IO.File")]
    public void Feature_ConDueñoCuyaEntidadChocaConUnTipoDeNet_PideOtroNombre(string feature, string tipo)
    {
        MoldeException error = Assert.Throws<MoldeException>(() => Planear("feature", feature, "--con-dueño"));

        Assert.Contains(tipo, error.Message, StringComparison.Ordinal);
        Assert.Contains("--entidad", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Contract_HaciaUnaFeatureConUnaSliceQueSeLlamaComoElOrigen_NombraElTipoDesdeLaRaiz()
    {
        Escribir(Planear("feature", "Invoices"));
        Escribir(Planear("feature", "Payments"));
        Escribir(Planear("query", "Payments", "--feature", "Invoices"));
        Escribir(Planear("evento", "PaymentRefunded", "--feature", "Payments"));

        string feature = Leer(Planear("contract", "PaymentRefunded", "--feature", "Payments", "--para", "Invoices"), "InvoicesFeature.cs");

        Assert.Contains("AddIntegrationEventHandler<global::Acme.Shop.Features.Payments.Contracts.PaymentRefundedInfo,", feature, StringComparison.Ordinal);
    }

    [Fact]
    public void Comando_ConLaRutaDeUnaSliceInterna_SeAcepta()
    {
        Escribir(Planear("feature", "Invoices"));
        string feature = _proyecto.ArchivoDeFeature("Invoices");
        File.WriteAllText(feature, File.ReadAllText(feature).TrimEnd().TrimEnd('}') + """

                public void MapInternalEndpoints(RouteGroupBuilder internalApi)
                {
                    CheckInvoices.CheckInvoicesEndpoint.Map(internalApi);
                }
            }

            """);
        Directory.CreateDirectory(Path.Combine(_proyecto.Feature("Invoices"), "CheckInvoices"));
        File.WriteAllText(Path.Combine(_proyecto.Feature("Invoices"), "CheckInvoices", "CheckInvoicesEndpoint.cs"), "internalApi.MapPost(\"/invoice-checks\", HandleAsync);");

        Resultado resultado = Planear("comando", "CheckInvoice", "--feature", "Invoices", "--ruta", "/invoice-checks");

        Assert.Contains(resultado.Plan.Rutas, r => r.EndsWith("CheckInvoiceEndpoint.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void Query_EnUnGrupoAnonimo_FallaSinEscribir()
    {
        Escribir(Planear("feature", "Invoices"));
        string feature = _proyecto.ArchivoDeFeature("Invoices");
        File.WriteAllText(feature, File.ReadAllText(feature).Replace(".RequireAuthorization()", ".AllowAnonymous()", StringComparison.Ordinal));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("query", "GetInvoiceStatus", "--feature", "Invoices"));

        Assert.Contains("es anónimo", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Public")]
    [InlineData("Platform")]
    [InlineData("Wolverine")]
    public void Feature_CuyoSchemaEsCompartido_FallaSinEscribir(string feature)
    {
        MoldeException error = Assert.Throws<MoldeException>(() => Planear("feature", feature));

        Assert.Contains("propio schema", error.Message, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        Directory.Delete(_raiz, recursive: true);
    }

    private Resultado Planear(params string[] args) => Cli.Planear(_proyecto, Argumentos.Leer(args));

    private static void Escribir(Resultado resultado) => resultado.Plan.Escribir(TextWriter.Null);

    private static string Leer(Resultado resultado, string archivo) =>
        resultado.Plan.Leer(resultado.Plan.Rutas.Single(r => Path.GetFileName(r) == archivo));
}
