namespace Molde;

public static class PiezaEvento
{
    public static Resultado Planear(Proyecto proyecto, Argumentos argumentos)
    {
        argumentos.Admite("feature");
        string evento = argumentos.Nombre("el evento, un hecho en pasado (InvoicePaid)");
        Nombres.ValidarPascal(evento, "El evento");
        string feature = argumentos.Requerida("feature");
        proyecto.ExigirFeature(feature);
        proyecto.ExigirContexto(feature);

        var plan = new Plan(proyecto);
        string raiz = proyecto.Nombre;
        var valores = new Valores(proyecto).Con("Feature", feature).Con("Evento", evento);
        plan.Crear(Path.Combine(proyecto.Feature(feature), "Domain", "Events", $"{evento}.cs"), Plantillas.Llenar("evento/Evento.cs", valores));
        NombresDelBus.Declarar(plan, feature, feature, NombresDelBus.ExchangePropio(plan, feature), evento, NombresDelBus.Nombre(feature, evento), NombresDelBus.VersionPropia(plan, feature));

        Registro.EnModelo(plan, feature, "modelBuilder.MapOutbox();", $"{raiz}.Infrastructure.Messaging");
        string clase = NombresDelBus.Clase(feature);
        Registro.EnServicios(plan, feature, $"services.AddOutbox<{feature}DbContext>();", $"{raiz}.Infrastructure.Messaging.Outbox");
        Registro.EnServicios(
            plan,
            feature,
            $"services.AddOutboxEvent<{evento}>({clase}.{evento}, {clase}.Version);",
            $"{raiz}.Features.{feature}.Domain.Events",
            $"{raiz}.Features.{feature}.MessageNames",
            $"{raiz}.Infrastructure.Messaging.Outbox");

        return new Resultado(
            plan,
            [new Migracion(feature, $"Add{evento}", Inicial: false)],
            [$"Anotá {evento} en la transición de la entidad que lo causa (IHasDomainEvents); para que otra feature lo reciba, corré `contract {evento} --feature {feature} --para <Feature>`."]);
    }
}
