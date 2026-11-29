namespace Molde;

public static class PiezaSlice
{
    public static Resultado Planear(Proyecto proyecto, Argumentos argumentos, bool esQuery)
    {
        argumentos.Admite("feature", "ruta");
        string slice = argumentos.Nombre("el nombre de la slice, verbo + sustantivo (CreateInvoice)");
        string feature = argumentos.Requerida("feature");
        proyecto.ExigirFeature(feature);
        proyecto.ExigirSliceNueva(feature, slice);

        var plan = new Plan(proyecto);
        string archivoDeFeature = proyecto.ArchivoDeFeature(feature);
        (string grupo, string prefijo) = ArchivoCSharp.GrupoDeRutas(plan.Leer(archivoDeFeature), proyecto.Relativa(archivoDeFeature));
        string ruta = argumentos.Opcional("ruta") ?? "/" + Nombres.Kebab(slice);
        if (ruta.Length > 0 && !ruta.StartsWith('/'))
            throw new MoldeException($"--ruta empieza con '/' o es vacía: '{ruta}'");

        var valores = new Valores(proyecto)
            .Con("Feature", feature)
            .Con("Slice", slice)
            .Con("Grupo", grupo)
            .Con("Ruta", ruta)
            .Con("RutaDePrueba", "api/v1" + prefijo + ruta);

        string tipo = esQuery ? "query" : "comando";
        string mensaje = slice + (esQuery ? "Query" : "Command");
        string carpeta = Path.Combine(proyecto.Feature(feature), slice);
        string[] piezas = esQuery
            ? ["Query", "QueryHandler", "QueryValidator", "Endpoint", "Response", "Tests"]
            : ["Command", "CommandHandler", "CommandValidator", "Endpoint", "Request", "Tests"];
        foreach (string pieza in piezas)
            plan.Crear(Path.Combine(carpeta, $"{slice}{pieza}.cs"), Plantillas.Llenar($"{tipo}/{pieza}.cs", valores));

        Registro.EnServicios(
            plan,
            feature,
            $"services.AddMediatorHandler<{slice}.{mensaje}.Handler>(MediatorTransaction.{(esQuery ? "None" : "Atomic")});",
            $"{proyecto.Nombre}.Infrastructure.Messaging",
            $"{proyecto.Nombre}.Infrastructure.Messaging.Mediator");
        Registro.EnServicios(plan, feature, $"services.AddSingleton<IValidator<{slice}.{mensaje}>, {slice}.{mensaje}Validator>();", "FluentValidation");
        Registro.EnRutas(plan, feature, $"{slice}.{slice}Endpoint.Map({grupo});");

        return new Resultado(plan, [], []);
    }
}
