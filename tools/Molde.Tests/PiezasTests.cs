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
                "backend/Features/Invoices/ListInvoices/ListInvoicesItem.cs",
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

    [Fact]
    public void Feature_ConDueño_DaLosPermisosComoLaReferencia()
    {
        string permisos = Leer(Planear("feature", "Invoices", "--con-dueño"), "InvoicesPermissions.cs");

        Assert.Contains("new(Create, [AppRoles.User, AppRoles.Admin, AppRoles.SuperAdmin]),", permisos, StringComparison.Ordinal);
        Assert.Contains("new(Read, [AppRoles.Admin, AppRoles.SuperAdmin]),", permisos, StringComparison.Ordinal);
        Assert.Contains("new(Update, [AppRoles.Admin, AppRoles.SuperAdmin]),", permisos, StringComparison.Ordinal);
        Assert.Contains("new(Delete, [AppRoles.Admin, AppRoles.SuperAdmin]),", permisos, StringComparison.Ordinal);
    }

    [Fact]
    public void Comando_ConAlta_PideElPermisoCreateAntesDeGuardarYSuTestCubreEl403()
    {
        EscribirContratoDeAuth();
        Escribir(Planear("feature", "Invoices", "--con-dueño"));

        Resultado resultado = Planear("comando", "CreateInvoice", "--feature", "Invoices", "--alta");

        string handler = Leer(resultado, "CreateInvoiceCommandHandler.cs");
        int permiso = handler.IndexOf("if (!await _auth.HasPermissionAsync(command.CallerId, InvoicesPermissions.Create, ct))", StringComparison.Ordinal);
        int alta = handler.IndexOf("Invoice entity = Invoice.Create(command.CallerId, _clock.GetUtcNow());", StringComparison.Ordinal);
        Assert.True(permiso >= 0 && alta > permiso, handler);
        Assert.Contains("return InvoiceErrors.Forbidden;", handler, StringComparison.Ordinal);
        Assert.Contains("public static readonly Error Forbidden", Leer(resultado, "InvoiceErrors.cs"), StringComparison.Ordinal);
        string tests = Leer(resultado, "CreateInvoiceTests.cs");
        Assert.Contains("await _fixture.SetRoleAsync(alice.UserName, AppRoles.User, member: false);", tests, StringComparison.Ordinal);
        Assert.Contains("Assert.Equal(HttpStatusCode.Forbidden, response.Status);", tests, StringComparison.Ordinal);
        Assert.Empty(resultado.Avisos);
        Assert.Contains("    Task<bool> HasPermissionAsync(string userId, string permission, CancellationToken ct);\n\n    Task<bool> CanAccessAsync(", Leer(resultado, "IAuthModule.cs"), StringComparison.Ordinal);
        Assert.Contains("_access.HasPermissionAsync(userId, permission, ct);", Leer(resultado, "AuthModule.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Feature_ConDueño_TraeLaVersionQueManejaElDominioComoTokenDeConcurrencia()
    {
        Resultado resultado = Planear("feature", "Invoices", "--con-dueño");

        string entidad = Leer(resultado, "Invoice.cs");
        Assert.Contains("public int Version { get; private set; }", entidad, StringComparison.Ordinal);
        Assert.Contains("        Version = 1,\n", entidad, StringComparison.Ordinal);
        Assert.Contains("public void Update(DateTimeOffset now) => Touch(now);", entidad, StringComparison.Ordinal);
        Assert.Contains("        UpdatedAt = now;\n        Version++;\n", entidad, StringComparison.Ordinal);
        string configuracion = Leer(resultado, "InvoiceConfiguration.cs");
        Assert.Contains("builder.Property(e => e.Version)\n            .IsConcurrencyToken();", configuracion, StringComparison.Ordinal);
        Assert.DoesNotContain("IsRowVersion", configuracion, StringComparison.Ordinal);
    }

    [Fact]
    public void Comando_ConAlta_Responde201ConElIdYLaVersionSinGuardarEnElHandler()
    {
        EscribirContratoDeAuth();
        Escribir(Planear("feature", "Invoices", "--con-dueño"));

        Resultado resultado = Planear("comando", "CreateInvoice", "--feature", "Invoices", "--alta");

        Assert.Contains("internal sealed record CreateInvoiceResponse(Guid Id, int Version);", Leer(resultado, "CreateInvoiceResponse.cs"), StringComparison.Ordinal);
        string handler = Leer(resultado, "CreateInvoiceCommandHandler.cs");
        Assert.Contains("return new CreateInvoiceResponse(entity.Id, entity.Version);", handler, StringComparison.Ordinal);
        Assert.DoesNotContain("SaveChanges", handler, StringComparison.Ordinal);
        string endpoint = Leer(resultado, "CreateInvoiceEndpoint.cs");
        Assert.Contains("bus.InvokeAsync<ErrorOr<CreateInvoiceResponse>>(command, ct);", endpoint, StringComparison.Ordinal);
        Assert.Contains("Results.Created((string?)null, value)", endpoint, StringComparison.Ordinal);
        Assert.Contains("Assert.Equal(1, response.Payload.RootElement.GetProperty(\"version\").GetInt32());", Leer(resultado, "CreateInvoiceTests.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Comando_ConEdicion_HaceUnPutQueComparaLaVersionYTraduceElConflictoA409()
    {
        EscribirContratoDeAuth();
        Escribir(Planear("feature", "Invoices", "--con-dueño"));
        Escribir(Planear("comando", "CreateInvoice", "--feature", "Invoices", "--alta"));

        Resultado resultado = Planear("comando", "UpdateInvoice", "--feature", "Invoices", "--edicion");

        Assert.Contains("invoices.MapPut(\"/{id:guid}\", HandleAsync);", Leer(resultado, "UpdateInvoiceEndpoint.cs"), StringComparison.Ordinal);
        Assert.Contains("internal sealed record UpdateInvoiceRequest(int? Version);", Leer(resultado, "UpdateInvoiceRequest.cs"), StringComparison.Ordinal);
        Assert.Contains("RuleFor(x => x.Version).NotNull();", Leer(resultado, "UpdateInvoiceCommandValidator.cs"), StringComparison.Ordinal);
        string handler = Leer(resultado, "UpdateInvoiceCommandHandler.cs");
        int noExiste = handler.IndexOf("return InvoiceErrors.NotFound(command.Id);", StringComparison.Ordinal);
        int acceso = handler.IndexOf("_auth.CanAccessAsync(command.CallerId, entity, InvoicesPermissions.Update, ct)", StringComparison.Ordinal);
        int version = handler.IndexOf("if (entity.Version != command.Version)", StringComparison.Ordinal);
        int transicion = handler.IndexOf("entity.Update(_clock.GetUtcNow());", StringComparison.Ordinal);
        int guarda = handler.IndexOf("await _db.SaveChangesAsync(ct);", StringComparison.Ordinal);
        int conflicto = handler.IndexOf("catch (DbUpdateConcurrencyException)", StringComparison.Ordinal);
        Assert.True(noExiste >= 0 && acceso > noExiste && version > acceso && transicion > version && guarda > transicion && conflicto > guarda, handler);
        Assert.Contains("return new UpdateInvoiceResponse(entity.Id, entity.Version);", handler, StringComparison.Ordinal);
        string tests = Leer(resultado, "UpdateInvoiceTests.cs");
        Assert.Contains("$\"api/v1/invoices/{id}\"", tests, StringComparison.Ordinal);
        Assert.Contains("Assert.Equal(HttpStatusCode.Conflict, stale);", tests, StringComparison.Ordinal);
        Assert.Contains("await _fixture.SetRoleAsync(bob.UserName, AppRoles.Admin, member: true);", tests, StringComparison.Ordinal);
    }

    [Fact]
    public void Comando_ConEdicion_ConLosErroresDeLaEntidadSinConflict_FallaSinEscribir()
    {
        EscribirContratoDeAuth();
        Escribir(Planear("feature", "Invoices", "--con-dueño"));
        File.WriteAllText(Path.Combine(_proyecto.Feature("Invoices"), "InvoiceErrors.cs"), "internal static class InvoiceErrors { NotFound Forbidden }\n");

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("comando", "UpdateInvoice", "--feature", "Invoices", "--edicion"));

        Assert.Contains("no tiene Conflict", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Comando_ConEdicion_SobreUnaEntidadSinVersion_FallaSinEscribir()
    {
        EscribirContratoDeAuth();
        Escribir(Planear("feature", "Invoices", "--con-dueño"));
        string entidad = Path.Combine(_proyecto.Feature("Invoices"), "Domain", "Invoice.cs");
        File.WriteAllText(entidad, File.ReadAllText(entidad).Replace("public int Version { get; private set; }", string.Empty, StringComparison.Ordinal));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("comando", "UpdateInvoice", "--feature", "Invoices", "--edicion"));

        Assert.Contains("IsConcurrencyToken()", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--alta")]
    [InlineData("--por-id")]
    public void Comando_ConEdicionYOtraFormaDeAcceso_Falla(string otra)
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("comando", "UpdateInvoice", "--feature", "Invoices", "--edicion", otra));

        Assert.Contains("--edicion no va con --alta ni con --por-id", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Comando_ConAlta_ConElContratoDeAuthYaCompleto_NoLoToca()
    {
        EscribirContratoDeAuth();
        Escribir(Planear("feature", "Invoices", "--con-dueño"));
        Escribir(Planear("comando", "CreateInvoice", "--feature", "Invoices", "--alta"));

        Resultado resultado = Planear("comando", "ImportInvoice", "--feature", "Invoices", "--alta");

        Assert.DoesNotContain(resultado.Plan.Rutas, r => r.Contains(Path.Combine("Features", "Auth"), StringComparison.Ordinal));
    }

    [Fact]
    public void Query_PorId_Responde404AntesQue403ConDueñoOPermisoYSuTestPruebaAlRolConElPermiso()
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));

        Resultado resultado = Planear("query", "GetInvoice", "--feature", "Invoices", "--por-id");

        Assert.Contains("invoices.MapGet(\"/{id:guid}\", HandleAsync);", Leer(resultado, "GetInvoiceEndpoint.cs"), StringComparison.Ordinal);
        string handler = Leer(resultado, "GetInvoiceQueryHandler.cs");
        int noExiste = handler.IndexOf("return InvoiceErrors.NotFound(query.Id);", StringComparison.Ordinal);
        int acceso = handler.IndexOf("if (!await _auth.CanAccessAsync(query.CallerId, found, InvoicesPermissions.Read, ct))", StringComparison.Ordinal);
        Assert.True(noExiste >= 0 && acceso > noExiste, handler);
        Assert.Contains(".Select(e => new Owned(e.OwnerId, new GetInvoiceResponse(e.Id, e.Version)))", handler, StringComparison.Ordinal);
        string tests = Leer(resultado, "GetInvoiceTests.cs");
        Assert.Contains("$\"api/v1/invoices/{id}\"", tests, StringComparison.Ordinal);
        Assert.Contains("await _fixture.SetRoleAsync(bob.UserName, AppRoles.Admin, member: true);", tests, StringComparison.Ordinal);
        Assert.Contains("Assert.Equal(HttpStatusCode.Forbidden, await SendAsync(bob, id));", tests, StringComparison.Ordinal);
        Assert.Contains("Assert.Equal(HttpStatusCode.NotFound, await SendAsync(alice, Guid.NewGuid()));", tests, StringComparison.Ordinal);
    }

    [Fact]
    public void Comando_PorId_PideUpdateSinPermisoExplicitoYReusaLosErroresDeLaEntidad()
    {
        EscribirContratoDeAuth();
        Escribir(Planear("feature", "Invoices", "--con-dueño"));
        Escribir(Planear("comando", "CreateInvoice", "--feature", "Invoices", "--alta"));

        Resultado resultado = Planear("comando", "ArchiveInvoice", "--feature", "Invoices", "--por-id");

        Assert.DoesNotContain(resultado.Plan.Rutas, r => r.EndsWith("InvoiceErrors.cs", StringComparison.Ordinal));
        Assert.Contains("invoices.MapPost(\"/{id:guid}/archive-invoice\", HandleAsync).WithIdempotency<ArchiveInvoiceRequest>();", Leer(resultado, "ArchiveInvoiceEndpoint.cs"), StringComparison.Ordinal);
        Assert.Contains("_auth.CanAccessAsync(command.CallerId, entity, InvoicesPermissions.Update, ct)", Leer(resultado, "ArchiveInvoiceCommandHandler.cs"), StringComparison.Ordinal);
        Assert.Contains("$\"api/v1/invoices/{id}/archive-invoice\"", Leer(resultado, "ArchiveInvoiceTests.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Comando_ConAlta_EnUnaFeatureQueDeclaraSoloCreateYRead_SeAcepta()
    {
        EscribirContratoDeAuth();
        Escribir(Planear("feature", "Invoices", "--con-dueño"));
        string permisos = Path.Combine(_proyecto.Feature("Invoices"), "Access", "InvoicesPermissions.cs");
        File.WriteAllText(permisos, """
            internal sealed class InvoicesPermissions : IFeaturePermissions
            {
                public const string Create = "Permissions.Invoices.Create";
                public const string Read = "Permissions.Invoices.Read";

                public IReadOnlyList<PermissionGrant> Grants { get; } =
                [
                    new(Create, [AppRoles.User, AppRoles.SuperAdmin]),
                    new(Read, [AppRoles.Admin, AppRoles.SuperAdmin]),
                ];
            }

            """);

        Resultado resultado = Planear("comando", "CreateInvoice", "--feature", "Invoices", "--alta");

        Assert.Contains("InvoicesPermissions.Create", Leer(resultado, "CreateInvoiceCommandHandler.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/{paid:bool}")]
    [InlineData("/{legacyId:guid:regex(^[a-fA-F0-9-]{{36}}$)}")]
    [InlineData("/{id:guid:minlength(36)}")]
    [InlineData("/{prefix}-{suffix}")]
    public void PorId_JuntoAUnaRutaConOtraRestriccionEnElMismoSegmento_FallaSinEscribir(string otra)
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));
        Directory.CreateDirectory(Path.Combine(_proyecto.Feature("Invoices"), "ListPaid"));
        File.WriteAllText(Path.Combine(_proyecto.Feature("Invoices"), "ListPaid", "ListPaidEndpoint.cs"), $"invoices.MapGet(\"{otra}\", HandleAsync);");
        string feature = _proyecto.ArchivoDeFeature("Invoices");
        File.WriteAllText(feature, File.ReadAllText(feature).Replace("ListInvoices.ListInvoicesEndpoint.Map(invoices);", "ListInvoices.ListInvoicesEndpoint.Map(invoices);\n        ListPaid.ListPaidEndpoint.Map(invoices);", StringComparison.Ordinal));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("query", "GetInvoice", "--feature", "Invoices", "--por-id"));

        Assert.Contains("aunque cambie su forma o su restricción", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PorId_JuntoAUnaRutaQueNoEstaEscritaComoTexto_FallaSinEscribir()
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));
        Directory.CreateDirectory(Path.Combine(_proyecto.Feature("Invoices"), "GetLegacyInvoice"));
        File.WriteAllText(Path.Combine(_proyecto.Feature("Invoices"), "GetLegacyInvoice", "GetLegacyInvoiceEndpoint.cs"), "invoices.MapGet(LegacyRoutes.ById, HandleAsync);");
        string feature = _proyecto.ArchivoDeFeature("Invoices");
        File.WriteAllText(feature, File.ReadAllText(feature).Replace("ListInvoices.ListInvoicesEndpoint.Map(invoices);", "ListInvoices.ListInvoicesEndpoint.Map(invoices);\n        GetLegacyInvoice.GetLegacyInvoiceEndpoint.Map(invoices);", StringComparison.Ordinal));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("query", "GetInvoice", "--feature", "Invoices", "--por-id"));

        Assert.Contains("no está escrita como un solo texto literal relativo al grupo (LegacyRoutes.ById)", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PorId_JuntoAUnaRutaArmadaConUnTextoYUnaConstante_FallaSinEscribir()
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));
        Directory.CreateDirectory(Path.Combine(_proyecto.Feature("Invoices"), "GetLegacyInvoice"));
        File.WriteAllText(Path.Combine(_proyecto.Feature("Invoices"), "GetLegacyInvoice", "GetLegacyInvoiceEndpoint.cs"), "invoices.MapGet(\"/\" + ByIdSegment, HandleAsync);");
        string feature = _proyecto.ArchivoDeFeature("Invoices");
        File.WriteAllText(feature, File.ReadAllText(feature).Replace("ListInvoices.ListInvoicesEndpoint.Map(invoices);", "ListInvoices.ListInvoicesEndpoint.Map(invoices);" + Environment.NewLine + "        GetLegacyInvoice.GetLegacyInvoiceEndpoint.Map(invoices);", StringComparison.Ordinal));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("query", "GetInvoice", "--feature", "Invoices", "--por-id"));

        Assert.Contains("no está escrita como un solo texto literal relativo al grupo (\"/\" + ByIdSegment)", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("invoices.MapMethods(\"/{invoiceId:guid}\", [HttpMethods.Get], HandleAsync);", true)]
    [InlineData("invoices.Map(\"/{invoiceId:guid}\", HandleAsync);", true)]
    [InlineData("invoices.Map(ArchiveRoute, HandleAsync);", true)]
    [InlineData("invoices.MapGet(\"~/{legacyId:guid}\", HandleAsync);", true)]
    [InlineData("invoices.MapGet(\"/{legacyId:guid}/arch\\u0069ve\", HandleAsync);", true)]
    [InlineData("invoices.MapGet(\n            \"/status\",\n            HandleAsync);", false)]
    [InlineData("invoices.MapPost(\"/{invoiceId:guid}\", HandleAsync);", false)]
    public void PorId_MiraTodaRegistracionQueAtiendeSuVerbo(string registro, bool choca)
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));
        Directory.CreateDirectory(Path.Combine(_proyecto.Feature("Invoices"), "GetOldInvoice"));
        File.WriteAllText(Path.Combine(_proyecto.Feature("Invoices"), "GetOldInvoice", "GetOldInvoiceEndpoint.cs"), registro);
        string feature = _proyecto.ArchivoDeFeature("Invoices");
        File.WriteAllText(feature, File.ReadAllText(feature).Replace("ListInvoices.ListInvoicesEndpoint.Map(invoices);", "ListInvoices.ListInvoicesEndpoint.Map(invoices);" + Environment.NewLine + "        GetOldInvoice.GetOldInvoiceEndpoint.Map(invoices);", StringComparison.Ordinal));

        Func<Resultado> generar = () => Planear("query", "GetInvoice", "--feature", "Invoices", "--por-id");

        if (choca)
            Assert.Throws<MoldeException>(generar);
        else
            Assert.Contains(generar().Plan.Rutas, r => r.EndsWith("GetInvoiceEndpoint.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void PorId_ConUnaSliceRegistradaSinElPrefijoDeSuCarpeta_LaMiraIgual()
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));
        Directory.CreateDirectory(Path.Combine(_proyecto.Feature("Invoices"), "GetOldInvoice"));
        File.WriteAllText(Path.Combine(_proyecto.Feature("Invoices"), "GetOldInvoice", "GetOldInvoiceEndpoint.cs"), "invoices.MapGet(" + '"' + "/{invoiceId:guid}" + '"' + ", HandleAsync);");
        string feature = _proyecto.ArchivoDeFeature("Invoices");
        File.WriteAllText(feature, File.ReadAllText(feature).Replace("ListInvoices.ListInvoicesEndpoint.Map(invoices);", "ListInvoices.ListInvoicesEndpoint.Map(invoices);" + Environment.NewLine + "        GetOldInvoiceEndpoint.Map(invoices);", StringComparison.Ordinal));

        Assert.Throws<MoldeException>(() => Planear("query", "GetInvoice", "--feature", "Invoices", "--por-id"));
    }

    [Fact]
    public void Proyecto_ConSuProyectoDeTests_LoCompilaEnVezDelMonolito()
    {
        Assert.Null(_proyecto.Pruebas);
        Directory.CreateDirectory(Path.Combine(_raiz, "backend", "Tests"));
        File.WriteAllText(Path.Combine(_raiz, "backend", "Tests", "Acme.Shop.Tests.csproj"), "<Project />");

        Assert.Equal(Path.Combine(_raiz, "backend", "Tests", "Acme.Shop.Tests.csproj"), _proyecto.Pruebas);
    }

    [Fact]
    public void PorId_ConUnPermisoQueTieneTodoUsuario_FallaSinEscribir()
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("query", "GetInvoice", "--feature", "Invoices", "--por-id", "--permiso", "Create"));

        Assert.Contains("pasaría cualquier usuario", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PorId_ConUnaRutaDeOtraSliceQueSoloCambiaElNombreDelParametro_FallaSinEscribir()
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));
        Escribir(Planear("query", "GetInvoice", "--feature", "Invoices", "--por-id"));
        string endpoint = Path.Combine(_proyecto.Feature("Invoices"), "GetInvoice", "GetInvoiceEndpoint.cs");
        File.WriteAllText(endpoint, File.ReadAllText(endpoint).Replace("{id:guid}", "{invoiceId:guid}", StringComparison.Ordinal));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("query", "ReadInvoice", "--feature", "Invoices", "--por-id"));

        Assert.Contains("ya mapea GET /invoices/{invoiceId:guid}", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("comando", "--alta")]
    [InlineData("query", "--por-id")]
    public void Acceso_EnUnaFeatureSinDueño_PideCrearlaConDueño(string pieza, string opcion)
    {
        Escribir(Planear("feature", "Invoices"));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear(pieza, "TouchInvoice", "--feature", "Invoices", opcion));

        Assert.Contains("--con-dueño", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("query", "--alta")]
    [InlineData("comando", "--alta", "--por-id")]
    [InlineData("comando", "--alta", "--permiso", "Update")]
    public void Acceso_ConOpcionesQueNoVanJuntas_FallaSinEscribir(string pieza, params string[] opciones)
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));

        Assert.Throws<MoldeException>(() => Planear([pieza, "TouchInvoice", "--feature", "Invoices", .. opciones]));
    }

    [Fact]
    public void Query_ConListado_PaginaPorKeysetLasDeQuienLlamaProyectandoSinRastrear()
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));

        Resultado resultado = Planear("query", "ListPaidInvoices", "--feature", "Invoices", "--listado", "--ruta", "/paid");

        Assert.Contains("invoices.MapGet(\"/paid\", HandleAsync);", Leer(resultado, "ListPaidInvoicesEndpoint.cs"), StringComparison.Ordinal);
        string handler = Leer(resultado, "ListPaidInvoicesQueryHandler.cs");
        Assert.Contains("_db.Invoices.Where(e => e.OwnerId == query.CallerId)", handler, StringComparison.Ordinal);
        Assert.Contains("EF.Functions.LessThan(", handler, StringComparison.Ordinal);
        Assert.Contains(".Take(query.PageSize + 1)", handler, StringComparison.Ordinal);
        Assert.Contains(".Select(e => new ListPaidInvoicesItem(e.Id, e.CreatedAt, e.Version))", handler, StringComparison.Ordinal);
        Assert.Contains(".AsNoTracking()", handler, StringComparison.Ordinal);
        Assert.DoesNotContain("Skip(", handler, StringComparison.Ordinal);
        Assert.DoesNotContain("CanAccess", handler, StringComparison.Ordinal);
        Assert.Contains("RuleFor(x => x.Cursor).ValidCursor();", Leer(resultado, "ListPaidInvoicesQueryValidator.cs"), StringComparison.Ordinal);
        Assert.Contains("internal sealed record ListPaidInvoicesItem(Guid Id, DateTimeOffset CreatedAt, int Version);", Leer(resultado, "ListPaidInvoicesItem.cs"), StringComparison.Ordinal);
        Assert.Contains("$\"api/v1/invoices/paid{query}\"", Leer(resultado, "ListPaidInvoicesTests.cs"), StringComparison.Ordinal);
        Assert.Empty(resultado.Avisos);
        Assert.DoesNotContain(resultado.Plan.Rutas, r => r.EndsWith("InvoiceErrors.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void Feature_ConDueño_NaceConLaListaDeQuienLlamaPaginadaPorKeyset()
    {
        Resultado resultado = Planear("feature", "Invoices", "--con-dueño");

        Assert.Contains("invoices.MapGet(\"\", HandleAsync);", Leer(resultado, "ListInvoicesEndpoint.cs"), StringComparison.Ordinal);
        string handler = Leer(resultado, "ListInvoicesQueryHandler.cs");
        Assert.Contains("_db.Invoices.Where(e => e.OwnerId == query.CallerId)", handler, StringComparison.Ordinal);
        Assert.Contains("KeysetCursor.Encode(items[^1].CreatedAt, items[^1].Id)", handler, StringComparison.Ordinal);
        Assert.Contains("ListInvoicesItem.cs", resultado.Plan.Rutas.Select(Path.GetFileName));
        Assert.Contains(resultado.Avisos, aviso => aviso.Contains("keyset", StringComparison.Ordinal));
    }

    [Fact]
    public void Feature_SinDueño_NaceConUnaQueryDeRelleno()
    {
        Resultado resultado = Planear("feature", "Reports");

        Assert.Contains("new ListReportsResponse(query.CallerId)", Leer(resultado, "ListReportsQueryHandler.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(resultado.Plan.Rutas, r => Path.GetFileName(r) == "ListReportsItem.cs");
    }

    [Theory]
    [InlineData("comando", "--listado")]
    [InlineData("query", "--listado", "--por-id")]
    [InlineData("query", "--listado", "--permiso", "Read")]
    public void Listado_ConOpcionesQueNoVanJuntas_FallaSinEscribir(string pieza, params string[] opciones)
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));

        Assert.Throws<MoldeException>(() => Planear([pieza, "ListInvoices", "--feature", "Invoices", .. opciones]));
    }

    [Fact]
    public void Listado_EnUnaFeatureSinDueño_PideCrearlaConDueño()
    {
        Escribir(Planear("feature", "Invoices"));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("query", "ListInvoices", "--feature", "Invoices", "--listado"));

        Assert.Contains("--con-dueño", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Listado_SobreUnaEntidadSinCreatedAt_FallaSinEscribir()
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));
        string entidad = Path.Combine(_proyecto.Feature("Invoices"), "Domain", "Invoice.cs");
        File.WriteAllText(entidad, File.ReadAllText(entidad).Replace("public DateTimeOffset CreatedAt", "public DateTimeOffset IssuedAt", StringComparison.Ordinal));

        MoldeException error = Assert.Throws<MoldeException>(() => Planear("query", "ListInvoices", "--feature", "Invoices", "--listado"));

        Assert.Contains("keyset", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Comando_SinAccesoEnUnaFeatureConDueño_AvisaDeAltaYPorId()
    {
        Escribir(Planear("feature", "Invoices", "--con-dueño"));

        Resultado resultado = Planear("comando", "RecalculateInvoices", "--feature", "Invoices");

        Assert.Contains(resultado.Avisos, aviso => aviso.Contains("--alta", StringComparison.Ordinal) && aviso.Contains("--por-id", StringComparison.Ordinal) && aviso.Contains("DUNE0037", StringComparison.Ordinal));
    }

    public void Dispose()
    {
        Directory.Delete(_raiz, recursive: true);
    }

    private void EscribirContratoDeAuth()
    {
        string auth = _proyecto.Feature("Auth");
        Directory.CreateDirectory(Path.Combine(auth, "Contracts"));
        File.WriteAllText(Path.Combine(auth, "Contracts", "IAuthModule.cs"), """
            public interface IAuthModule
            {
                Task<bool> CanAccessAsync(string callerId, IOwnedResource resource, string permission, CancellationToken ct);
            }

            """);
        File.WriteAllText(Path.Combine(auth, "AuthModule.cs"), """
            internal sealed class AuthModule : IAuthModule
            {
                public Task<bool> CanAccessAsync(string callerId, IOwnedResource resource, string permission, CancellationToken ct) =>
                    _access.CanAccessAsync(callerId, resource, permission, ct);
            }

            """);
    }

    private Resultado Planear(params string[] args) => Cli.Planear(_proyecto, Argumentos.Leer(args));

    private static void Escribir(Resultado resultado) => resultado.Plan.Escribir(TextWriter.Null);

    private static string Leer(Resultado resultado, string archivo) =>
        resultado.Plan.Leer(resultado.Plan.Rutas.Single(r => Path.GetFileName(r) == archivo));
}
