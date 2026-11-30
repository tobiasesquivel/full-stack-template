namespace Molde;

public static class PiezaContract
{
    public static Resultado Planear(Proyecto proyecto, Argumentos argumentos)
    {
        argumentos.Admite("feature", "para", "slice");
        string evento = argumentos.Nombre("el evento que se publica como contrato (InvoicePaid)");
        Nombres.ValidarPascal(evento, "El evento");
        string feature = argumentos.Requerida("feature");
        string para = argumentos.Requerida("para");
        proyecto.ExigirFeature(feature);
        proyecto.ExigirFeature(para);
        if (feature == para)
            throw new MoldeException("un contrato es para otra feature: --para no puede ser la misma que --feature");

        string carpeta = proyecto.Feature(feature);
        string archivoDelEvento = Path.Combine(carpeta, "Domain", "Events", $"{evento}.cs");
        if (!File.Exists(archivoDelEvento))
            throw new MoldeException($"no existe {proyecto.Relativa(archivoDelEvento)}; corré primero `evento {evento} --feature {feature}`");

        var plan = new Plan(proyecto);
        (string exchange, string nombre, int version) = NombresDelBus.Leer(plan, feature, evento);
        string publicar = $"Publish{evento}";
        proyecto.ExigirSliceNueva(feature, publicar);

        var valores = new Valores(proyecto).Con("Feature", feature).Con("Evento", evento);
        plan.Crear(Path.Combine(carpeta, "Contracts", $"{evento}Info.cs"), Plantillas.Llenar("contract/Info.cs", valores));
        plan.Crear(Path.Combine(carpeta, publicar, $"{evento}Publisher.cs"), Plantillas.Llenar("contract/Publisher.cs", valores));

        string raiz = proyecto.Nombre;
        string clase = NombresDelBus.Clase(feature);
        Registro.EnServicios(
            plan,
            feature,
            $"services.AddIntegrationEventPublication<{evento}Info>({clase}.{evento}, {clase}.Version, {clase}.Exchange);",
            $"{raiz}.Features.{feature}.Contracts",
            $"{raiz}.Features.{feature}.MessageNames",
            $"{raiz}.Infrastructure.Messaging");
        Registro.EnServicios(
            plan,
            feature,
            $"services.AddEventHandler<{evento}, {publicar}.{evento}Publisher>();",
            $"{raiz}.Features.{feature}.Domain.Events",
            $"{raiz}.Infrastructure.Messaging.Outbox");

        string slice = argumentos.Opcional("slice") ?? $"Apply{evento}";
        IReadOnlyList<string> avisos = PiezaConsumidor.PlanearEn(plan, para, slice, feature, evento, exchange, nombre, version, contrato: true);

        return new Resultado(plan, [new Migracion(para, $"Add{slice}", Inicial: false)], avisos);
    }
}
