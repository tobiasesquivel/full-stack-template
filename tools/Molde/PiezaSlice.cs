using System.Text.RegularExpressions;

namespace Molde;

public static class PiezaSlice
{
    public static Resultado Planear(Proyecto proyecto, Argumentos argumentos, bool esQuery)
    {
        argumentos.Admite("feature", "ruta", "alta", "por-id", "permiso", "entidad");
        string slice = argumentos.Nombre("el nombre de la slice, verbo + sustantivo (CreateInvoice)");
        string feature = argumentos.Requerida("feature");
        proyecto.ExigirFeature(feature);

        bool alta = argumentos.Bandera("alta");
        bool porId = argumentos.Bandera("por-id");
        string? permiso = argumentos.Opcional("permiso");
        string? entidad = argumentos.Opcional("entidad");
        if (alta && esQuery)
            throw new MoldeException("--alta es de un comando: una query no da de alta");
        if (alta && porId)
            throw new MoldeException("--alta y --por-id no van juntas: el alta crea un recurso nuevo y --por-id carga uno que ya existe");
        if (permiso is not null && !porId)
            throw new MoldeException("--permiso va con --por-id: el alta pide siempre el permiso Create de su feature");
        if (entidad is not null && !alta && !porId)
            throw new MoldeException("--entidad va con --alta o --por-id");

        var plan = new Plan(proyecto);
        Acceso? acceso = alta || porId
            ? Acceso.Leer(plan, feature, alta, entidad, alta ? Acceso.PermisoDeAlta : permiso ?? (esQuery ? "Read" : "Update"))
            : null;
        string ruta = argumentos.Opcional("ruta") ?? (porId && esQuery ? string.Empty : "/" + Nombres.Kebab(slice));
        PlanearEn(plan, feature, slice, ruta, esQuery, acceso);

        IReadOnlyList<string> entidades = acceso is null ? Acceso.EntidadesConDueño(plan, feature) : [];
        return new Resultado(
            plan,
            [],
            entidades.Count == 0
                ? []
                : [$"{feature} tiene una entidad con dueño ({string.Join(", ", entidades)}) y {slice} no chequea el acceso: si la slice da de alta una, generala con --alta; si carga una por su id, con --por-id. Si escribís esa carga o esa alta a mano, DUNE0037 no compila sin el chequeo de dueño o permiso."]);
    }

    public static void PlanearEn(Plan plan, string feature, string slice, string ruta, bool esQuery, Acceso? acceso = null)
    {
        Proyecto proyecto = plan.Proyecto;
        proyecto.ExigirSliceNueva(feature, slice);
        if (ruta.Length > 0 && !ruta.StartsWith('/'))
            throw new MoldeException($"--ruta empieza con '/' o es vacía: '{ruta}'");

        if (!Regex.IsMatch(ruta, "^(/[a-z0-9-]+)*$"))
            throw new MoldeException($"--ruta '{ruta}': el molde genera rutas de segmentos literales en minúsculas, dígitos y guiones, sin parámetros; para cargar la entidad con dueño por su Id usá --por-id, que suma /{{id:guid}} adelante, y otro parámetro agregalo (con su test) cuando escribas el dominio");

        string archivoDeFeature = proyecto.ArchivoDeFeature(feature);
        string textoDeFeature = plan.Leer(archivoDeFeature);
        (string grupo, string prefijo, bool autenticado, bool anonimo) = ArchivoCSharp.GrupoDeRutas(textoDeFeature, proyecto.Relativa(archivoDeFeature));
        if (anonimo)
            throw new MoldeException($"el grupo {prefijo} de {feature} es anónimo (AllowAnonymous) y la slice que genera el molde lee el usuario de la sesión; generala en una feature cuyo grupo pida sesión");

        bool porId = acceso is { Alta: false };
        string rutaCompleta = porId ? "/{id:guid}" + ruta : ruta;
        ExigirRutaLibre(proyecto, feature, textoDeFeature, esQuery ? "Get" : "Post", prefijo, rutaCompleta);
        var valores = new Valores(proyecto)
            .Con("Feature", feature)
            .Con("Slice", slice)
            .Con("Grupo", grupo)
            .Con("Ruta", rutaCompleta)
            .Con("Autorizacion", autenticado ? string.Empty : ".RequireAuthorization()")
            .Con("RutaDePrueba", "api/v1" + prefijo + (porId ? "/{id}" + ruta : ruta));

        string tipo = esQuery ? "query" : "comando";
        string variante = tipo;
        if (acceso is not null)
        {
            variante = acceso.Alta ? "alta" : tipo + "-por-id";
            valores
                .Con("Entidad", acceso.Entidad)
                .Con("DbSet", acceso.DbSet)
                .Con("Permiso", acceso.Permiso)
                .Con("Rol", acceso.Rol);
            acceso.PlanearErrores(plan, feature);
            acceso.PlanearContratoDeAuth(plan);
        }

        string mensaje = slice + (esQuery ? "Query" : "Command");
        string carpeta = Path.Combine(proyecto.Feature(feature), slice);
        string[] piezas = esQuery
            ? ["Query", "QueryHandler", "QueryValidator", "Endpoint", "Response", "Tests"]
            : ["Command", "CommandHandler", "CommandValidator", "Endpoint", "Request", "Tests"];
        foreach (string pieza in piezas)
        {
            string plantilla = Plantillas.Existe($"{variante}/{pieza}.cs") ? $"{variante}/{pieza}.cs" : $"{tipo}/{pieza}.cs";
            plan.Crear(Path.Combine(carpeta, $"{slice}{pieza}.cs"), Plantillas.Llenar(plantilla, valores));
        }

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
                    throw new MoldeException($"{proyecto.Relativa(endpoint)} ya mapea {verbo.ToUpperInvariant()} {prefijo}{mapeo.Groups[1].Value}: ASP.NET compara rutas sin mayúsculas y con dos iguales no sabe cuál correr, y el molde cuenta como iguales dos parámetros en el mismo segmento aunque cambie su restricción ({{id:guid}} y {{x:bool}}), porque no imita al router; elegí otra con --ruta");
            }
        }
    }

    private static string Normalizar(string ruta)
    {
        const char Parametro = '\0';
        var normal = new System.Text.StringBuilder();
        string plantilla = ruta.TrimEnd('/');
        for (int i = 0; i < plantilla.Length; i++)
        {
            char c = plantilla[i];
            bool doble = i + 1 < plantilla.Length && plantilla[i + 1] == c;
            if (c == '{' && !doble)
            {
                for (i++; i < plantilla.Length; i++)
                {
                    if (plantilla[i] != '}')
                        continue;
                    if (i + 1 < plantilla.Length && plantilla[i + 1] == '}')
                    {
                        i++;
                        continue;
                    }

                    break;
                }

                normal.Append(Parametro);
                continue;
            }

            if (c is '{' or '}' && doble)
                i++;

            normal.Append(char.ToLowerInvariant(c));
        }

        return normal.ToString();
    }
}
