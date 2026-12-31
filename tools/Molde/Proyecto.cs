namespace Molde;

public sealed class Proyecto
{
    public static readonly IReadOnlySet<string> CarpetasTecnicas = new HashSet<string>(StringComparer.Ordinal)
    {
        "Contracts", "Domain", "Persistence", "Access", "MessageNames", "Telemetry",
    };

    private Proyecto(string raiz, string monolito)
    {
        Raiz = raiz;
        Monolito = monolito;
        Nombre = Path.GetFileNameWithoutExtension(monolito);
    }

    public string Raiz { get; }

    public string Monolito { get; }

    public string Nombre { get; }

    public string Backend => Path.Combine(Raiz, "backend");

    public IReadOnlyList<string> CarpetasDeCodigo =>
        [Backend, .. new[] { Path.Combine(Raiz, "gateway") }.Where(Directory.Exists)];

    public string CarpetaDelMonolito => Path.GetDirectoryName(Monolito)!;

    public string? Pruebas
    {
        get
        {
            string carpeta = Path.Combine(Backend, "Tests");
            string[] proyectos = Directory.Exists(carpeta) ? Directory.GetFiles(carpeta, "*.csproj") : [];
            return proyectos.Length == 1 ? proyectos[0] : null;
        }
    }

    public static Proyecto Encontrar(string desde)
    {
        for (DirectoryInfo? carpeta = new(desde); carpeta is not null; carpeta = carpeta.Parent)
        {
            string hosts = Path.Combine(carpeta.FullName, "backend", "Hosts", "Monolith");
            if (!Directory.Exists(hosts))
                continue;

            string[] proyectos = Directory.GetFiles(hosts, "*.csproj");
            if (proyectos.Length != 1)
                throw new MoldeException($"{hosts} tiene que tener un solo .csproj y tiene {proyectos.Length}");

            return new Proyecto(carpeta.FullName, proyectos[0]);
        }

        throw new MoldeException($"no encuentro backend/Hosts/Monolith/ desde {desde}: corré el molde dentro del proyecto");
    }

    public string Feature(string feature) => Path.Combine(Backend, "Features", feature);

    public string ArchivoDeFeature(string feature) => Path.Combine(Feature(feature), $"{feature}Feature.cs");

    public string ArchivoDeContexto(string feature) => Path.Combine(Feature(feature), "Persistence", $"{feature}DbContext.cs");

    public string ProyectoDeMigraciones(string carpeta)
    {
        if (Relativa(carpeta).StartsWith("backend/Features/", StringComparison.Ordinal))
            return Monolito;

        string platform = Path.Combine(Backend, "Platform");
        string[] proyectos = Directory.Exists(platform) ? Directory.GetFiles(platform, "*.csproj") : [];
        if (proyectos.Length != 1)
            throw new MoldeException($"las migraciones de {Relativa(carpeta)} son de backend/Platform/, que tiene que tener un solo .csproj y tiene {proyectos.Length}");

        return proyectos[0];
    }

    public List<string> Archivos(params string[] extensiones) =>
        [.. CarpetasDeCodigo.SelectMany(carpeta => Fuentes.Archivos(carpeta, extensiones))];

    public string Relativa(string ruta) => Path.GetRelativePath(Raiz, ruta).Replace('\\', '/');

    public void ExigirFeature(string feature)
    {
        Nombres.ValidarPascal(feature, "La feature");
        if (!File.Exists(ArchivoDeFeature(feature)))
            throw new MoldeException($"no existe la feature {feature}: falta {Relativa(ArchivoDeFeature(feature))}; creala con `feature {feature}`");
    }

    public void ExigirContexto(string feature)
    {
        if (!File.Exists(ArchivoDeContexto(feature)))
            throw new MoldeException($"la feature {feature} no tiene {Relativa(ArchivoDeContexto(feature))}; esta pieza guarda en el contexto de su feature");
    }

    public void ExigirSliceNueva(string feature, string slice)
    {
        Nombres.ValidarPascal(slice, "La slice");
        if (slice == feature || CarpetasTecnicas.Contains(slice))
            throw new MoldeException($"'{slice}' no puede ser una slice: es el nombre de la feature o de una carpeta técnica ({string.Join(", ", CarpetasTecnicas)})");

        string carpeta = Path.Combine(Feature(feature), slice);
        if (Directory.Exists(carpeta))
            throw new MoldeException($"ya existe {Relativa(carpeta)}");
    }
}
