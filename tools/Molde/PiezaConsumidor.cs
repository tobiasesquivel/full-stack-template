namespace Molde;

public static class PiezaConsumidor
{
    public static Resultado Planear(Proyecto proyecto, Argumentos argumentos)
    {
        argumentos.Admite("feature", "contract", "de", "evento");
        string slice = argumentos.Nombre("la slice que consume, verbo + sustantivo (ApplyPaymentReceived)");
        string feature = argumentos.Requerida("feature");
        proyecto.ExigirFeature(feature);

        var plan = new Plan(proyecto);
        IReadOnlyList<string> avisos;
        string? contrato = argumentos.Opcional("contract");
        if (contrato is not null)
        {
            if (argumentos.Opcional("de") is not null || argumentos.Opcional("evento") is not null)
                throw new MoldeException("usá --contract <Feature>.<Evento> o --de <Origen> --evento <Evento>, no los dos");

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

            (string exchange, string nombre, int version) = NombresDelBus.Leer(plan, origen, evento);
            avisos = PlanearEn(plan, feature, slice, origen, evento, exchange, nombre, version, contrato: true);
        }
        else
        {
            string origen = argumentos.Requerida("de");
            string evento = argumentos.Requerida("evento");
            Nombres.ValidarPascal(origen, "El origen");
            Nombres.ValidarPascal(evento, "El evento");
            if (Directory.Exists(proyecto.Feature(origen)))
                throw new MoldeException($"{origen} es una feature de este proceso: consumí su contrato con `--contract {origen}.{evento}`, porque Wolverine acepta un solo tipo por nombre en un proceso");

            avisos = PlanearEn(plan, feature, slice, origen, evento, NombresDelBus.Exchange(origen), NombresDelBus.Nombre(origen, evento), 1, contrato: false);
        }

        return new Resultado(plan, [new Migracion(feature, $"Add{slice}", Inicial: false)], avisos);
    }

    public static IReadOnlyList<string> PlanearEn(Plan plan, string feature, string slice, string origen, string evento, string exchange, string nombre, int version, bool contrato)
    {
        Proyecto proyecto = plan.Proyecto;
        proyecto.ExigirContexto(feature);
        proyecto.ExigirSliceNueva(feature, slice);
        NombresDelBus.ExigirSinConsumidor(plan, nombre, contrato ? $"{proyecto.Nombre}.Features.{origen}.Contracts.{evento}Info" : null);
        NombresDelBus.Declarar(plan, feature, origen, exchange, evento, nombre, version);

        string raiz = proyecto.Nombre;
        string mensaje = contrato ? $"{evento}Info" : $"{evento}IntegrationEvent";
        string[] delMensaje = contrato ? [$"{raiz}.Features.{origen}.Contracts"] : [];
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
            .. delMensaje]));
        plan.Crear(Path.Combine(carpeta, $"{slice}.cs"), Plantillas.Llenar("consumidor/Operacion.cs", valores));

        valores.Con("Usings", ArchivoCSharp.BloqueDeUsings([
            $"{raiz}.Infrastructure.Messaging",
            $"{raiz}.Infrastructure.Messaging.Bus",
            .. delMensaje]));
        plan.Crear(Path.Combine(carpeta, $"{evento}Consumer.cs"), Plantillas.Llenar("consumidor/Consumer.cs", valores));
        string? aviso = null;
        string eventoDeOrigen = Path.Combine(proyecto.Feature(origen), "Domain", "Events", $"{evento}.cs");
        if (!contrato)
        {
            plan.Crear(Path.Combine(carpeta, $"{evento}IntegrationEvent.cs"), Plantillas.Llenar("consumidor/IntegrationEvent.cs", valores));
            aviso = $"{slice} no trae test: en este proceso nadie publica \"{nombre}\"; probalo cuando el otro proceso exista.";
        }
        else if (!plan.Existe(eventoDeOrigen) || !plan.Leer(eventoDeOrigen).Contains($"record {evento}(Guid Id, DateTimeOffset OccurredAt)", StringComparison.Ordinal))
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
        string tipo = contrato ? $"global::{raiz}.Features.{origen}.Contracts.{mensaje}" : $"{slice}.{mensaje}";
        Registro.EnServicios(plan, feature, $"services.AddScoped<{slice}.{slice}>();");
        Registro.EnServicios(
            plan,
            feature,
            $"services.AddIntegrationEventHandler<{tipo}, {slice}.{evento}Consumer>({clase}.{evento}, {clase}.Version, {clase}.Exchange, {slice}.{slice}.Consumer);",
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
