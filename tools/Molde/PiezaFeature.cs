namespace Molde;

public static class PiezaFeature
{
    public static Resultado Planear(Proyecto proyecto, Argumentos argumentos)
    {
        argumentos.Admite("con-dueño", "con-dueno", "entidad");
        string feature = argumentos.Nombre("el nombre de la feature, en plural (Invoices)");
        Nombres.ValidarPascal(feature, "La feature");
        if (Proyecto.CarpetasTecnicas.Contains(feature))
            throw new MoldeException($"'{feature}' es el nombre de una carpeta técnica, no de una feature");

        if (Directory.Exists(proyecto.Feature(feature)))
            throw new MoldeException($"ya existe {proyecto.Relativa(proyecto.Feature(feature))}");

        string esquema = Nombres.Minusculas(feature);
        if (esquema is "public" or "platform" or "wolverine" or "information_schema")
            throw new MoldeException($"la feature '{feature}' tendría el schema '{esquema}', que es de PostgreSQL o compartido por todo el proyecto; cada feature guarda sus tablas en su propio schema, elegí otro nombre");

        bool conDueño = argumentos.Bandera("con-dueño", "con-dueno");
        if (!conDueño && argumentos.Opcional("entidad") is not null)
            throw new MoldeException("--entidad va con --con-dueño");

        string grupo = Nombres.Camel(feature);
        if (grupo == "api")
            grupo = "apiGroup";
        var valores = new Valores(proyecto)
            .Con("Feature", feature)
            .Con("Grupo", Nombres.PalabrasReservadas.Contains(grupo) ? "@" + grupo : grupo)
            .Con("Prefijo", "/" + Nombres.Kebab(feature))
            .Con("Esquema", esquema);

        var plan = new Plan(proyecto);
        plan.Crear(proyecto.ArchivoDeFeature(feature), Plantillas.Llenar("feature/Feature.cs", valores));
        if (!conDueño)
        {
            plan.Crear(proyecto.ArchivoDeContexto(feature), Plantillas.Llenar("feature/DbContext.cs", valores));
        }
        else
        {
            string entidad = argumentos.Opcional("entidad") ?? Nombres.Singular(feature);
            Nombres.ValidarPascal(entidad, "La entidad");
            if (Nombres.TipoImplicito(entidad) is { } choca)
                throw new MoldeException($"la entidad '{entidad}' choca con {choca}, que entra por los using implícitos de .NET; pasá otro nombre con --entidad (por ejemplo {feature}Item)");
            if (entidad == feature)
                throw new MoldeException($"la entidad y la feature no pueden llamarse igual ('{entidad}'): pasá otro nombre con --entidad");

            valores.Con("Entidad", entidad);
            string carpeta = proyecto.Feature(feature);
            plan.Crear(proyecto.ArchivoDeContexto(feature), Plantillas.Llenar("feature/DbContextConDueno.cs", valores));
            plan.Crear(Path.Combine(carpeta, "Domain", $"{entidad}.cs"), Plantillas.Llenar("feature/Entidad.cs", valores));
            plan.Crear(Path.Combine(carpeta, "Persistence", $"{entidad}Configuration.cs"), Plantillas.Llenar("feature/EntidadConfiguration.cs", valores));
            plan.Crear(Path.Combine(carpeta, "Access", $"{feature}Permissions.cs"), Plantillas.Llenar("feature/Permissions.cs", valores));
            plan.Crear(Path.Combine(carpeta, $"DeleteOwned{feature}", $"DeleteOwned{feature}.cs"), Plantillas.Llenar("feature/DeleteOwned.cs", valores));
            Registro.EnServicios(
                plan,
                feature,
                $"services.AddScoped<IAccountClosureParticipant, DeleteOwned{feature}.DeleteOwned{feature}>();",
                $"{proyecto.Nombre}.Infrastructure.Persistence.Ownership");
        }

        string primera = $"List{feature}";
        string? entidadConDueño = conDueño ? argumentos.Opcional("entidad") ?? Nombres.Singular(feature) : null;
        PiezaSlice.PlanearEn(plan, feature, primera, string.Empty, esQuery: true, listado: entidadConDueño is null ? null : new Listado(entidadConDueño, feature));

        string ruta = "/" + Nombres.Kebab(feature);
        return new Resultado(
            plan,
            [new Migracion(feature, "InitialCreate", Inicial: true)],
            [conDueño
                ? $"{feature} nace con la query {primera} (GET {ruta}): la lista de las entidades de quien llama, de la más nueva a la más vieja, paginada por keyset y proyectada sin rastrear (lo mismo que genera `query <Slice> --feature {feature} --listado`). Cuando la entidad tenga campos, sumalos a {primera}Item y a su Select. El alta de la entidad se genera con `comando <Slice> --feature {feature} --alta`, la edición con `--edicion` y cada slice que la carga por su id con `--por-id`: así chequean el acceso (DUNE0037) y la versión (DUNE0038)."
                : $"{feature} nace con la query {primera} (GET {ruta}), así check-structure ve una slice con su test; reemplazá su respuesta por la lista de verdad o borrala cuando sumes otra slice. Si la lista es de entidades con dueño, la feature nace con --con-dueño y la trae paginada por keyset."]);
    }
}
