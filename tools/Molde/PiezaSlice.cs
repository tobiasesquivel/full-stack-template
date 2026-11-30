using System.Text.RegularExpressions;

namespace Molde;

public static class PiezaSlice
{
    public static Resultado Planear(Proyecto proyecto, Argumentos argumentos, bool esQuery)
    {
        argumentos.Admite("feature", "ruta");
        string slice = argumentos.Nombre("el nombre de la slice, verbo + sustantivo (CreateInvoice)");
        string feature = argumentos.Requerida("feature");
        proyecto.ExigirFeature(feature);

        var plan = new Plan(proyecto);
        PlanearEn(plan, feature, slice, argumentos.Opcional("ruta") ?? "/" + Nombres.Kebab(slice), esQuery);
        return new Resultado(plan, [], []);
    }

    public static void PlanearEn(Plan plan, string feature, string slice, string ruta, bool esQuery)
    {
        Proyecto proyecto = plan.Proyecto;
        proyecto.ExigirSliceNueva(feature, slice);
        if (ruta.Length > 0 && !ruta.StartsWith('/'))
            throw new MoldeException($"--ruta empieza con '/' o es vacía: '{ruta}'");

        string archivoDeFeature = proyecto.ArchivoDeFeature(feature);
        (string grupo, string prefijo, bool autenticado) = ArchivoCSharp.GrupoDeRutas(plan.Leer(archivoDeFeature), proyecto.Relativa(archivoDeFeature));
        ExigirRutaLibre(proyecto, feature, esQuery ? "Get" : "Post", prefijo, ruta);
        var valores = new Valores(proyecto)
            .Con("Feature", feature)
            .Con("Slice", slice)
            .Con("Grupo", grupo)
            .Con("Ruta", ruta)
            .Con("Autorizacion", autenticado ? string.Empty : ".RequireAuthorization()")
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
    }

    private static void ExigirRutaLibre(Proyecto proyecto, string feature, string verbo, string prefijo, string ruta)
    {
        string buscada = Normalizar(ruta);
        string carpeta = proyecto.Feature(feature);
        foreach (string endpoint in Directory.Exists(carpeta) ? Directory.EnumerateFiles(carpeta, "*Endpoint.cs", SearchOption.AllDirectories) : [])
        {
            foreach (Match mapeo in Regex.Matches(File.ReadAllText(endpoint), $@"\.Map{verbo}\(\s*""([^""]*)"""))
            {
                if (Normalizar(mapeo.Groups[1].Value) == buscada)
                    throw new MoldeException($"{proyecto.Relativa(endpoint)} ya mapea {verbo.ToUpperInvariant()} {prefijo}{ruta}: con dos rutas iguales ASP.NET no sabe cuál correr; elegí otra con --ruta");
            }
        }
    }

    private static string Normalizar(string ruta) => Regex.Replace(ruta.TrimEnd('/'), @"\{[^}]*\}", "{}");
}
