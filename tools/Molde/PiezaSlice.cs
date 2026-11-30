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
        string textoDeFeature = plan.Leer(archivoDeFeature);
        (string grupo, string prefijo, bool autenticado, bool anonimo) = ArchivoCSharp.GrupoDeRutas(textoDeFeature, proyecto.Relativa(archivoDeFeature));
        if (anonimo)
            throw new MoldeException($"el grupo {prefijo} de {feature} es anónimo (AllowAnonymous) y la slice que genera el molde lee el usuario de la sesión; generala en una feature cuyo grupo pida sesión");

        ExigirRutaLibre(proyecto, feature, textoDeFeature, esQuery ? "Get" : "Post", prefijo, ruta);
        var valores = new Valores(proyecto)
            .Con("Feature", feature)
            .Con("Slice", slice)
            .Con("Grupo", grupo)
            .Con("Ruta", ruta)
            .Con("Autorizacion", autenticado ? string.Empty : ".RequireAuthorization()")
            .Con("RutaDePrueba", "api/v1" + prefijo + ConValores(ruta));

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

    private static void ExigirRutaLibre(Proyecto proyecto, string feature, string textoDeFeature, string verbo, string prefijo, string ruta)
    {
        string buscada = Normalizar(ruta);
        string rutas = ArchivoCSharp.CuerpoDe(textoDeFeature, ArchivoCSharp.MapEndpoints, proyecto.Relativa(proyecto.ArchivoDeFeature(feature)));
        foreach (Match publica in Regex.Matches(rutas, @"\b(\w+)\.\1Endpoint\.Map\("))
        {
            string endpoint = Path.Combine(proyecto.Feature(feature), publica.Groups[1].Value, $"{publica.Groups[1].Value}Endpoint.cs");
            if (!File.Exists(endpoint))
                continue;

            foreach (Match mapeo in Regex.Matches(File.ReadAllText(endpoint), $@"\.Map{verbo}\(\s*""([^""]*)"""))
            {
                if (Normalizar(mapeo.Groups[1].Value) == buscada)
                    throw new MoldeException($"{proyecto.Relativa(endpoint)} ya mapea {verbo.ToUpperInvariant()} {prefijo}{mapeo.Groups[1].Value}: ASP.NET compara rutas sin mayúsculas y con dos iguales no sabe cuál correr; elegí otra con --ruta");
            }
        }
    }

    private static string Normalizar(string ruta) =>
        Regex.Replace(ruta.TrimEnd('/'), @"\{[^}:]*(:[^}]*)?\}|[^{}]+", m => m.Value.StartsWith('{') ? "{" + m.Groups[1].Value + "}" : m.Value.ToLowerInvariant());

    private static string ConValores(string ruta) =>
        Regex.Replace(ruta, @"\{[^}:]*(?::([^}]*))?\}", m => m.Groups[1].Value switch
        {
            var r when r.StartsWith("guid", StringComparison.OrdinalIgnoreCase) => "00000000-0000-0000-0000-000000000001",
            var r when r.StartsWith("int", StringComparison.OrdinalIgnoreCase) || r.StartsWith("long", StringComparison.OrdinalIgnoreCase) => "1",
            _ => "valor",
        });
}
