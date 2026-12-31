namespace Molde;

public static class PiezaConsumidor
{
    public static Resultado Planear(Proyecto proyecto, Argumentos argumentos)
    {
        argumentos.Admite("feature", "contract");
        string slice = argumentos.Nombre("la slice que consume, verbo + sustantivo (ApplyPaymentReceived)");
        string feature = argumentos.Requerida("feature");
        proyecto.ExigirFeature(feature);

        string contrato = argumentos.Requerida("contract");
        string[] partes = contrato.Split('.');
        if (partes.Length != 2)
            throw new MoldeException($"--contract va como <Feature>.<Evento> (Invoices.InvoicePaid), no '{contrato}'");

        (string origen, string evento) = (partes[0], partes[1]);
        proyecto.ExigirFeature(origen);
        Nombres.ValidarPascal(evento, "El evento");
        if (origen == feature)
            throw new MoldeException("una feature no consume su propio contrato");

        string info = Path.Combine(proyecto.Feature(origen), "Contracts", $"{evento}Info.cs");
        if (!File.Exists(info))
            throw new MoldeException($"no existe {proyecto.Relativa(info)}; corré primero `contract {evento} --feature {origen} --para {feature}`");

        var plan = new Plan(proyecto);
        (string nombre, int version) = NombresDelBus.Leer(plan, origen, evento);
        IReadOnlyList<string> avisos = PlanearEn(plan, feature, slice, origen, evento, nombre, version);
        return new Resultado(plan, [new Migracion(feature, $"Add{slice}", Inicial: false)], avisos);
    }

    public static IReadOnlyList<string> PlanearEn(Plan plan, string feature, string slice, string origen, string evento, string nombre, int version)
    {
        Proyecto proyecto = plan.Proyecto;
        string raiz = proyecto.Nombre;
        string contratos = $"{raiz}.Features.{origen}.Contracts";
        string mensaje = $"{evento}Info";
        proyecto.ExigirContexto(feature);
        proyecto.ExigirSliceNueva(feature, slice);
        NombresDelBus.ExigirSinConsumidor(plan, nombre, $"{contratos}.{mensaje}");
        NombresDelBus.Declarar(plan, feature, origen, evento, nombre, version);

        var valores = new Valores(proyecto)
            .Con("Feature", feature)
            .Con("Slice", slice)
            .Con("Evento", evento)
            .Con("Mensaje", mensaje)
            .Con("Cola", $"{Nombres.Minusculas(feature)}.{Nombres.Kebab(slice)}");

        string carpeta = Path.Combine(proyecto.Feature(feature), slice);
        valores.Con("Usings", ArchivoCSharp.BloqueDeUsings([
            "Microsoft.EntityFrameworkCore.Storage",
            $"{raiz}.Features.{feature}.Persistence",
            $"{raiz}.Infrastructure.Messaging",
            $"{raiz}.Infrastructure.Messaging.Inbox",
            contratos]));
        plan.Crear(Path.Combine(carpeta, $"{slice}.cs"), Plantillas.Llenar("consumidor/Operacion.cs", valores));

        valores.Con("Usings", ArchivoCSharp.BloqueDeUsings([
            $"{raiz}.Infrastructure.Messaging",
            $"{raiz}.Infrastructure.Messaging.Bus",
            contratos]));
        plan.Crear(Path.Combine(carpeta, $"{evento}Consumer.cs"), Plantillas.Llenar("consumidor/Consumer.cs", valores));
        string? aviso = null;
        string eventoDeOrigen = Path.Combine(proyecto.Feature(origen), "Domain", "Events", $"{evento}.cs");
        if (!plan.Existe(eventoDeOrigen) || !plan.Leer(eventoDeOrigen).Contains($"record {evento}(Guid Id, DateTimeOffset OccurredAt)", StringComparison.Ordinal))
        {
            aviso = $"{slice} no trae test: {proyecto.Relativa(eventoDeOrigen)} no tiene la forma que genera el molde ({evento}(Guid Id, DateTimeOffset OccurredAt)); escribí el test que lo guarda en el outbox de {origen} y espera el inbox de {feature}.";
        }
        else
        {
            valores
                .Con("Origen", origen)
                .Con("ClaseOrigen", NombresDelBus.Clase(origen))
                .Con("Esquema", Esquema(plan, feature))
                .Con("EsquemaOrigen", Esquema(plan, origen));
            plan.Crear(Path.Combine(carpeta, $"{slice}Tests.cs"), Plantillas.Llenar("consumidor/Tests.cs", valores));
        }

        Registro.EnModelo(plan, feature, "modelBuilder.MapInbox();", $"{raiz}.Infrastructure.Messaging");
        string clase = NombresDelBus.Clase(origen);
        Registro.EnServicios(plan, feature, $"services.AddScoped<{slice}.{slice}>();");
        Registro.EnServicios(
            plan,
            feature,
            $"services.AddIntegrationEventHandler<global::{contratos}.{mensaje}, {slice}.{evento}Consumer>({clase}.{evento}, {clase}.Version, {slice}.{slice}.Consumer);",
            [$"{raiz}.Features.{feature}.MessageNames", $"{raiz}.Infrastructure.Messaging"]);
        return aviso is null ? [] : [aviso];
    }

    private static string Esquema(Plan plan, string feature)
    {
        string contexto = plan.Proyecto.ArchivoDeContexto(feature);
        if (!plan.Existe(contexto))
            throw new MoldeException($"la feature {feature} no tiene {plan.Proyecto.Relativa(contexto)}");

        return ArchivoCSharp.Constante(plan.Leer(contexto), "Schema")
            ?? throw new MoldeException($"{plan.Proyecto.Relativa(contexto)} no declara la constante Schema");
    }
}
