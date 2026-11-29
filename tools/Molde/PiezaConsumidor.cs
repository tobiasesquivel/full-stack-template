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

            (string exchange, string nombre) = NombresDelBus.Leer(plan, origen, evento);
            PlanearEn(plan, feature, slice, origen, evento, exchange, nombre, contrato: true);
        }
        else
        {
            string origen = argumentos.Requerida("de");
            string evento = argumentos.Requerida("evento");
            Nombres.ValidarPascal(origen, "El origen");
            Nombres.ValidarPascal(evento, "El evento");
            if (Directory.Exists(proyecto.Feature(origen)))
                throw new MoldeException($"{origen} es una feature de este proceso: consumí su contrato con `--contract {origen}.{evento}`, porque Wolverine acepta un solo tipo por nombre en un proceso");

            PlanearEn(plan, feature, slice, origen, evento, NombresDelBus.Exchange(origen), NombresDelBus.Nombre(origen, evento), contrato: false);
        }

        return new Resultado(plan, [new Migracion(feature, $"Add{slice}", Inicial: false)], []);
    }

    public static void PlanearEn(Plan plan, string feature, string slice, string origen, string evento, string exchange, string nombre, bool contrato)
    {
        Proyecto proyecto = plan.Proyecto;
        proyecto.ExigirContexto(feature);
        proyecto.ExigirSliceNueva(feature, slice);
        NombresDelBus.ExigirSinConsumidor(plan, nombre);
        NombresDelBus.Declarar(plan, feature, origen, exchange, evento, nombre);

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
        if (!contrato)
        {
            plan.Crear(Path.Combine(carpeta, $"{evento}IntegrationEvent.cs"), Plantillas.Llenar("consumidor/IntegrationEvent.cs", valores));
        }
        else
        {
            string contexto = proyecto.ArchivoDeContexto(feature);
            string esquema = ArchivoCSharp.Constante(plan.Leer(contexto), "Schema")
                ?? throw new MoldeException($"{proyecto.Relativa(contexto)} no declara la constante Schema");
            valores.Con("Origen", origen).Con("Esquema", esquema);
            plan.Crear(Path.Combine(carpeta, $"{slice}Tests.cs"), Plantillas.Llenar("consumidor/Tests.cs", valores));
        }

        Registro.EnModelo(plan, feature, "modelBuilder.MapInbox();", $"{raiz}.Infrastructure.Messaging");
        string clase = NombresDelBus.Clase(origen);
        string tipo = contrato ? mensaje : $"{slice}.{mensaje}";
        Registro.EnServicios(plan, feature, $"services.AddScoped<{slice}.{slice}>();");
        Registro.EnServicios(
            plan,
            feature,
            $"services.AddIntegrationEventHandler<{tipo}, {slice}.{evento}Consumer>({clase}.{evento}, {clase}.Version, {clase}.Exchange, {slice}.{slice}.Consumer);",
            [$"{raiz}.Features.{feature}.MessageNames", $"{raiz}.Infrastructure.Messaging", .. delMensaje]);
    }
}
