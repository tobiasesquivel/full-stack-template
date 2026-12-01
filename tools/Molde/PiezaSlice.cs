using System.Text.RegularExpressions;

namespace Molde;

public static class PiezaSlice
{
    public static Resultado Planear(Proyecto proyecto, Argumentos argumentos, bool esQuery)
    {
        argumentos.Admite("feature", "ruta", "alta", "por-id", "edicion", "edición", "listado", "permiso", "entidad");
        string slice = argumentos.Nombre("el nombre de la slice, verbo + sustantivo (CreateInvoice)");
        string feature = argumentos.Requerida("feature");
        proyecto.ExigirFeature(feature);

        bool alta = argumentos.Bandera("alta");
        bool porId = argumentos.Bandera("por-id");
        bool edicion = argumentos.Bandera("edicion", "edición");
        bool listado = argumentos.Bandera("listado");
        string? permiso = argumentos.Opcional("permiso");
        string? entidad = argumentos.Opcional("entidad");
        if (alta && esQuery)
            throw new MoldeException("--alta es de un comando: una query no da de alta");
        if (alta && porId)
            throw new MoldeException("--alta y --por-id no van juntas: el alta crea un recurso nuevo y --por-id carga uno que ya existe");
        if (edicion && esQuery)
            throw new MoldeException("--edicion es de un comando: una query no edita");
        if (edicion && (alta || porId))
            throw new MoldeException("--edicion no va con --alta ni con --por-id: ya carga la entidad por su id y la edita con su versión");
        if (listado && !esQuery)
            throw new MoldeException("--listado es de una query: un listado lee");
        if (listado && porId)
            throw new MoldeException("--listado no va con --por-id: el listado devuelve las entidades de quien llama, de a una página, y --por-id carga una sola");
        if (permiso is not null && !porId && !edicion)
            throw new MoldeException(listado
                ? "--permiso no va con --listado: el listado filtra por el dueño en la consulta y no pide permiso, así un permiso administrativo no amplía la lista personal"
                : "--permiso va con --por-id o --edicion: el alta pide siempre el permiso Create de su feature");
        if (entidad is not null && !alta && !porId && !edicion && !listado)
            throw new MoldeException("--entidad va con --alta, --por-id, --edicion o --listado");

        var plan = new Plan(proyecto);
        Acceso? acceso = alta || porId || edicion
            ? Acceso.Leer(plan, feature, alta, edicion, entidad, alta ? Acceso.PermisoDeAlta : permiso ?? (esQuery ? "Read" : "Update"))
            : null;
        Listado? lista = listado ? Acceso.Listado(plan, feature, entidad) : null;
        string ruta = argumentos.Opcional("ruta") ?? ((porId && esQuery) || edicion || listado ? string.Empty : "/" + Nombres.Kebab(slice));
        PlanearEn(plan, feature, slice, ruta, esQuery, acceso, lista);

        IReadOnlyList<string> entidades = acceso is null && lista is null ? Acceso.EntidadesConDueño(plan, feature) : [];
        return new Resultado(
            plan,
            [],
            entidades.Count == 0
                ? []
                : [$"{feature} tiene una entidad con dueño ({string.Join(", ", entidades)}) y {slice} no chequea el acceso: si la slice da de alta una, generala con --alta; si la edita, con --edicion; si carga una por su id, con --por-id; si lista las de quien llama, con --listado. Si escribís esa carga o esa alta a mano, DUNE0037 no compila sin el chequeo de dueño o permiso."]);
    }

    public static void PlanearEn(Plan plan, string feature, string slice, string ruta, bool esQuery, Acceso? acceso = null, Listado? listado = null)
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
        string verbo = esQuery ? "Get" : acceso is { Edicion: true } ? "Put" : "Post";
        ExigirRutaLibre(proyecto, feature, textoDeFeature, verbo, prefijo, rutaCompleta);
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
            variante = acceso.Alta ? "alta" : acceso.Edicion ? "edicion" : tipo + "-por-id";
            valores
                .Con("Entidad", acceso.Entidad)
                .Con("DbSet", acceso.DbSet)
                .Con("Permiso", acceso.Permiso)
                .Con("Rol", acceso.Rol);
            acceso.PlanearErrores(plan, feature);
            acceso.PlanearContratoDeAuth(plan);
        }
        else if (listado is not null)
        {
            variante = "listado";
            valores
                .Con("Entidad", listado.Entidad)
                .Con("DbSet", listado.DbSet);
        }

        string mensaje = slice + (esQuery ? "Query" : "Command");
        string carpeta = Path.Combine(proyecto.Feature(feature), slice);
        string[] piezas = esQuery
            ? ["Query", "QueryHandler", "QueryValidator", "Endpoint", "Response", "Item", "Tests"]
            : ["Command", "CommandHandler", "CommandValidator", "Endpoint", "Request", "Response", "Tests"];
        foreach (string pieza in piezas.Where(p => Plantillas.Existe($"{variante}/{p}.cs") || Plantillas.Existe($"{tipo}/{p}.cs")))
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
        string rutas = ArchivoCSharp.CuerpoDe(textoDeFeature, ArchivoCSharp.MapEndpoints, proyecto.Relativa(proyecto.ArchivoDeFeature(feature)));
        foreach (Match publica in Regex.Matches(rutas, @"\b(\w+)Endpoint\.Map\("))
        {
            string endpoint = Path.Combine(proyecto.Feature(feature), publica.Groups[1].Value, $"{publica.Groups[1].Value}Endpoint.cs");
            if (!File.Exists(endpoint))
                continue;

            foreach (Match mapeo in Regex.Matches(File.ReadAllText(endpoint), @"\.(?<metodo>Map(?:Get|Post|Put|Delete|Patch|Methods)?)\s*\(\s*(?<ruta>""[^""]*""(?=\s*[,)])|[^,)]*)"))
            {
                string metodo = mapeo.Groups["metodo"].Value;
                if (metodo is not ("Map" or "MapMethods") && metodo != "Map" + verbo)
                    continue;

                string escrita = mapeo.Groups["ruta"].Value.Trim();
                bool literal = Regex.IsMatch(escrita, @"^""[^""~\\]*""$");
                if (!literal)
                    throw new MoldeException($"{proyecto.Relativa(endpoint)} registra una ruta con {metodo} que no está escrita como un solo texto literal relativo al grupo ({escrita}), así que el molde no puede saber si choca con la de la slice nueva; escribila como texto literal, sin `~`, y volvé a correr el molde");

                string existente = escrita[1..^1];
                if (Rutas.Chocan(existente, ruta))
                    throw new MoldeException($"{proyecto.Relativa(endpoint)} ya mapea {verbo.ToUpperInvariant()} {prefijo}{existente}{(metodo == "Map" + verbo ? string.Empty : $" con {metodo}")}: ASP.NET compara rutas sin mayúsculas y con dos iguales no sabe cuál correr, y el molde cuenta como iguales dos segmentos con parámetros aunque cambie su forma o su restricción ({{id:guid}}, {{x:bool}} o {{a}}-{{b}}), y suma los parámetros opcionales y los catch-all, porque no imita al router; elegí otra con --ruta");
            }
        }
    }
}
