using System.Text.RegularExpressions;

namespace Molde;

public sealed record Acceso(bool Alta, bool Edicion, string Entidad, string DbSet, string Permiso, string Rol)
{
    public const string PermisoDeAlta = "Create";

    public static Acceso Leer(Plan plan, string feature, bool alta, bool edicion, string? entidad, string permiso)
    {
        Proyecto proyecto = plan.Proyecto;
        string opcion = alta ? "--alta" : edicion ? "--edicion" : "--por-id";
        string archivoDePermisos = ArchivoDePermisos(proyecto, feature);
        if (!plan.Existe(archivoDePermisos))
            throw new MoldeException($"{opcion} chequea el acceso con los permisos de {feature} y no existe {proyecto.Relativa(archivoDePermisos)}: generá la feature con `feature {feature} --con-dueño` o declará sus permisos en ese archivo");

        string permisos = plan.Leer(archivoDePermisos);
        string[] declarados = [.. Regex.Matches(permisos, @"\bconst\s+string\s+(\w+)\s*=").Select(m => m.Groups[1].Value)];
        if (!declarados.Contains(permiso, StringComparer.Ordinal))
            throw new MoldeException($"{proyecto.Relativa(archivoDePermisos)} no declara el permiso {permiso} (declara {string.Join(", ", declarados)}); {(alta ? "el alta pide siempre Create: declaralo con su PermissionGrant" : "pasá otro con --permiso o declaralo con su PermissionGrant")}");

        string rol = alta ? "User" : RolQueLoTiene(proyecto, archivoDePermisos, permisos, permiso);
        string elegida = ElegirEntidad(plan, feature, entidad, opcion);
        string conjunto = ConjuntoDe(plan, feature, elegida, "la slice lo carga o lo da de alta por ahí");
        if (edicion)
            ExigirVersion(plan, feature, elegida);

        return new Acceso(alta, edicion, elegida, conjunto, permiso, rol);
    }

    public static Listado Listado(Plan plan, string feature, string? entidad)
    {
        string elegida = ElegirEntidad(plan, feature, entidad, "--listado");
        string archivo = Path.Combine(plan.Proyecto.Feature(feature), "Domain", $"{elegida}.cs");
        string texto = plan.Existe(archivo) ? plan.Leer(archivo) : string.Empty;
        if (!Regex.IsMatch(texto, @"\bGuid\s+Id\s*\{") || !Regex.IsMatch(texto, @"\bDateTimeOffset\s+CreatedAt\s*\{") || !Regex.IsMatch(texto, @"\bint\s+Version\s*\{"))
            throw new MoldeException($"--listado pagina por keyset con (CreatedAt, Id) y devuelve la versión, y {plan.Proyecto.Relativa(archivo)} no tiene `public Guid Id`, `public DateTimeOffset CreatedAt` o `public int Version`: la entidad que trae `feature --con-dueño` los tiene, con el índice (OwnerId, CreatedAt, Id) en su configuración; agregalos como ahí y volvé a correr el molde");

        return new Listado(elegida, ConjuntoDe(plan, feature, elegida, "el listado la lee por ahí"));
    }

    private static string ConjuntoDe(Plan plan, string feature, string entidad, string motivo)
    {
        Proyecto proyecto = plan.Proyecto;
        string contexto = plan.Leer(proyecto.ArchivoDeContexto(feature));
        Match conjunto = Regex.Match(contexto, $@"\bDbSet<{Regex.Escape(entidad)}>\s+(\w+)");
        if (!conjunto.Success)
            throw new MoldeException($"{proyecto.Relativa(proyecto.ArchivoDeContexto(feature))} no expone un DbSet<{entidad}>: {motivo}");

        return conjunto.Groups[1].Value;
    }

    public static IReadOnlyList<string> EntidadesConDueño(Plan plan, string feature)
    {
        string dominio = Path.Combine(plan.Proyecto.Feature(feature), "Domain");
        if (!Directory.Exists(dominio))
            return [];

        return [.. Directory.GetFiles(dominio, "*.cs")
            .Select(archivo => Regex.Match(plan.Leer(archivo), @"\bclass\s+(\w+)\s*:[^{]*\bIOwnedResource\b"))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value)
            .Order(StringComparer.Ordinal)];
    }

    public void PlanearErrores(Plan plan, string feature)
    {
        string archivo = Path.Combine(plan.Proyecto.Feature(feature), $"{Entidad}Errors.cs");
        if (!plan.Existe(archivo))
        {
            plan.Crear(archivo, Plantillas.Llenar("acceso/Errors.cs", new Valores(plan.Proyecto).Con("Feature", feature).Con("Entidad", Entidad)));
            return;
        }

        string texto = plan.Leer(archivo);
        string[] pedidos = Alta ? ["Forbidden"] : Edicion ? ["NotFound", "Forbidden", "Conflict"] : ["NotFound", "Forbidden"];
        string[] faltan = [.. pedidos.Where(miembro => !Regex.IsMatch(texto, $@"\b{miembro}\b"))];
        if (faltan.Length > 0)
            throw new MoldeException($"{plan.Proyecto.Relativa(archivo)} ya existe y no tiene {string.Join(" ni ", faltan)}: la slice responde 404 si no existe, 403 sin acceso y, si edita, 409 con una versión vieja, como {Entidad}Errors.NotFound(Guid), {Entidad}Errors.Forbidden y {Entidad}Errors.Conflict; agregalos y volvé a correr el molde");
    }

    public void PlanearContratoDeAuth(Plan plan)
    {
        if (!Alta)
            return;

        string auth = plan.Proyecto.Feature("Auth");
        AgregarAntes(plan, Path.Combine(auth, "Contracts", "IAuthModule.cs"), "    Task<bool> CanAccessAsync(",
            "    Task<bool> HasPermissionAsync(string userId, string permission, CancellationToken ct);\n\n");
        AgregarAntes(plan, Path.Combine(auth, "AuthModule.cs"), "    public Task<bool> CanAccessAsync(",
            "    public Task<bool> HasPermissionAsync(string userId, string permission, CancellationToken ct) =>\n        _access.HasPermissionAsync(userId, permission, ct);\n\n");
    }

    private static void AgregarAntes(Plan plan, string archivo, string ancla, string miembro)
    {
        string texto = plan.Leer(archivo);
        if (texto.Contains("HasPermissionAsync(string userId, string permission, CancellationToken ct)", StringComparison.Ordinal))
            return;

        int donde = texto.IndexOf(ancla, StringComparison.Ordinal);
        if (donde < 0)
            throw new MoldeException($"--alta pide el permiso con IAuthModule.HasPermissionAsync y no encontré dónde agregarlo en {plan.Proyecto.Relativa(archivo)} (busqué `{ancla.Trim()}`): agregalo a mano, delegando en AccessPolicy.HasPermissionAsync, y volvé a correr el molde");

        plan.Editar(archivo, actual => actual.Insert(donde, miembro));
    }

    private static void ExigirVersion(Plan plan, string feature, string entidad)
    {
        string archivo = Path.Combine(plan.Proyecto.Feature(feature), "Domain", $"{entidad}.cs");
        string texto = plan.Existe(archivo) ? plan.Leer(archivo) : string.Empty;
        if (!Regex.IsMatch(texto, @"\bint\s+Version\s*\{") || !Regex.IsMatch(texto, @"\bvoid\s+Update\s*\(\s*DateTimeOffset\s+\w+\s*\)"))
            throw new MoldeException($"--edicion compara la versión de {entidad} y la sube con su transición, y {plan.Proyecto.Relativa(archivo)} no tiene `public int Version` o `public void Update(DateTimeOffset now)`: la entidad que trae `feature --con-dueño` los tiene (Version arranca en 1 en Create y Touch la sube); agregalos como ahí, con Version mapeada con IsConcurrencyToken() en su configuración, y volvé a correr el molde");
    }

    private static string ArchivoDePermisos(Proyecto proyecto, string feature) =>
        Path.Combine(proyecto.Feature(feature), "Access", $"{feature}Permissions.cs");

    private static string RolQueLoTiene(Proyecto proyecto, string archivo, string permisos, string permiso)
    {
        Match grant = Regex.Match(permisos, $@"new\s*(?:PermissionGrant\s*)?\(\s*{Regex.Escape(permiso)}\s*,\s*\[([^\]]*)\]");
        string[] roles = grant.Success
            ? [.. Regex.Matches(grant.Groups[1].Value, @"AppRoles\.(\w+)").Select(m => m.Groups[1].Value)]
            : [];
        if (roles.Contains("User", StringComparer.Ordinal))
            throw new MoldeException($"{proyecto.Relativa(archivo)} le da {permiso} a AppRoles.User: --por-id deja pasar al dueño o a quien tenga el permiso, y con {permiso} pasaría cualquier usuario; pasá con --permiso uno que tengan solo los roles que ven recursos ajenos (Read, Update o Delete en la referencia)");

        if (roles.Length == 0)
            throw new MoldeException($"{proyecto.Relativa(archivo)} no le da {permiso} a ningún rol de AppRoles en un PermissionGrant: el test generado prueba que un rol con el permiso entra");

        return roles[0];
    }

    private static string ElegirEntidad(Plan plan, string feature, string? entidad, string opcion)
    {
        IReadOnlyList<string> entidades = EntidadesConDueño(plan, feature);
        if (entidad is not null)
        {
            if (!entidades.Contains(entidad, StringComparer.Ordinal))
                throw new MoldeException($"--entidad {entidad}: no es una clase de {feature}/Domain que implemente IOwnedResource ({(entidades.Count == 0 ? "no hay ninguna" : string.Join(", ", entidades))})");

            return entidad;
        }

        return entidades.Count switch
        {
            1 => entidades[0],
            0 => throw new MoldeException($"{opcion} {(opcion == "--listado" ? "lista las entidades con dueño de quien llama" : "chequea el acceso a una entidad con dueño")} y {feature}/Domain no tiene ninguna clase que implemente IOwnedResource: generá la feature con `feature {feature} --con-dueño`"),
            _ => throw new MoldeException($"{feature}/Domain tiene varias entidades con dueño ({string.Join(", ", entidades)}): elegí una con --entidad"),
        };
    }
}
