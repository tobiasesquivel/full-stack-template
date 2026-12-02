using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Molde;

public static partial class Inicializar
{
    public static void Ejecutar(Proyecto proyecto, Argumentos argumentos, Procesos procesos, TextWriter salida)
    {
        argumentos.Admite();
        argumentos.SinNombre();
        (string nombre, string origen, string repositorio) = LeerFst(proyecto);
        Nombres.ValidarNombreDeProyecto(nombre);
        ExigirProyectosUnicos(proyecto, nombre);
        if (Directory.Exists(Path.Combine(proyecto.Raiz, ".git")) || File.Exists(Path.Combine(proyecto.Raiz, ".git")))
            throw new MoldeException($"{proyecto.Raiz} ya tiene git: inicializar corre una sola vez, en el proyecto recién creado con dotnet new fst");

        foreach (string identidad in new[] { "GIT_AUTHOR_IDENT", "GIT_COMMITTER_IDENT" })
        {
            if (procesos.Capturar(proyecto.Raiz, "git", "var", identidad).Codigo != 0)
                throw new MoldeException("git no tiene identidad para el primer commit: configurá `git config --global user.name` y `user.email` (o GIT_AUTHOR_NAME y GIT_AUTHOR_EMAIL) y volvé a correr inicializar");
        }

        var dotnet = new Dotnet(proyecto, procesos);
        dotnet.RestaurarHerramientas();
        dotnet.Compilar();
        RehacerMigraciones(proyecto, dotnet, salida);
        dotnet.RegenerarWolverine(compilar: true);

        try
        {
            procesos.Correr(proyecto.Raiz, "git", "init", "-q", "-b", "main");
            procesos.Correr(proyecto.Raiz, "git", "add", "-A");
            procesos.Correr(
                proyecto.Raiz,
                "git",
                "commit",
                "-q",
                "-m",
                $"Proyecto creado con dotnet new fst desde {origen}",
                "-m",
                $"Template: {repositorio}/tree/{origen}");
        }
        catch
        {
            BorrarGit(proyecto);
            throw;
        }

        salida.WriteLine($"{nombre} quedó inicializado: primer commit desde {origen}.");
    }

    public static void ExigirProyectosUnicos(Proyecto proyecto, string nombre)
    {
        string[] soluciones = Directory.GetFiles(proyecto.Raiz, "*.slnx");
        if (soluciones.Length != 1)
            return;

        IEnumerable<string> repetidos = Regex.Matches(File.ReadAllText(soluciones[0]), @"Path=""([^""]+\.csproj)""")
            .Select(m => Path.GetFileNameWithoutExtension(m.Groups[1].Value))
            .GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);
        if (repetidos.FirstOrDefault() is { } repetido)
            throw new MoldeException($"con el nombre '{nombre}' la solución tiene dos proyectos llamados {repetido} y no compila; creá el proyecto de nuevo con otro nombre");
    }

    private static void BorrarGit(Proyecto proyecto)
    {
        var git = new DirectoryInfo(Path.Combine(proyecto.Raiz, ".git"));
        if (!git.Exists)
            return;

        foreach (FileInfo archivo in git.EnumerateFiles("*", SearchOption.AllDirectories))
            archivo.Attributes = FileAttributes.Normal;

        git.Delete(recursive: true);
    }

    public static (string Nombre, string Origen, string Repositorio) LeerFst(Proyecto proyecto)
    {
        string archivo = Path.Combine(proyecto.Raiz, "fst.json");
        if (!File.Exists(archivo))
            throw new MoldeException($"falta {archivo}: inicializar corre en un proyecto creado con `dotnet new fst -n <Nombre> --origen <sha>`");

        using JsonDocument fst = JsonDocument.Parse(File.ReadAllText(archivo));
        string Texto(string propiedad) =>
            fst.RootElement.TryGetProperty(propiedad, out JsonElement valor) && valor.ValueKind == JsonValueKind.String && valor.GetString() is { Length: > 0 } texto
                ? texto
                : throw new MoldeException($"fst.json no tiene '{propiedad}'");

        string origen = Texto("origen");
        if (!Sha().IsMatch(origen))
            throw new MoldeException($"el origen de fst.json ('{origen}') no es el sha completo de un commit: creá el proyecto con `--origen $(git rev-parse HEAD)`");

        return (Texto("nombre"), origen, Texto("repositorio"));
    }

    private static void RehacerMigraciones(Proyecto proyecto, Dotnet dotnet, TextWriter salida)
    {
        List<Historial> historiales = [.. Directory
            .EnumerateFiles(proyecto.Backend, "*ModelSnapshot.cs", SearchOption.AllDirectories)
            .Where(s => !EsSalida(proyecto, s) && !proyecto.Relativa(s).StartsWith("backend/Hosts/", StringComparison.Ordinal))
            .Select(s => Historial.Leer(proyecto, s))];

        string copia = Path.Combine(Path.GetTempPath(), $"molde-{Guid.NewGuid():N}");
        Dictionary<string, string> originales = new(StringComparer.OrdinalIgnoreCase);
        List<string> borrados = [];
        for (int i = 0; i < historiales.Count; i++)
        {
            string destino = Directory.CreateDirectory(Path.Combine(copia, i.ToString(CultureInfo.InvariantCulture))).FullName;
            foreach (string archivo in Directory.GetFiles(historiales[i].Carpeta, "*.cs"))
            {
                string apartado = Path.Combine(destino, Path.GetFileName(archivo));
                File.Copy(archivo, apartado);
                originales[archivo] = apartado;
            }
        }

        try
        {
            foreach (string archivo in originales.Keys)
            {
                File.Delete(archivo);
                borrados.Add(archivo);
            }

            foreach (Historial historial in historiales)
                salida.WriteLine($"apartado el historial de {historial.Contexto} ({proyecto.Relativa(historial.Carpeta)}); quedan {historial.AMano.Count} migraciones escritas a mano para rehacer");

            CrearMigraciones(proyecto, dotnet, historiales);
        }
        catch (Exception error)
        {
            List<string> sinVolver = Restaurar(proyecto, historiales, originales, borrados);
            if (sinVolver.Count > 0)
                throw new MoldeException($"inicializar falló ({error.Message}) y no pudo devolver {string.Join(", ", sinVolver.Select(proyecto.Relativa))}; copialos a mano desde {copia} antes de volver a correr");

            salida.WriteLine("inicializar falló: las migraciones volvieron a como estaban, así que se puede volver a correr");
            throw;
        }

        Directory.Delete(copia, recursive: true);
    }

    private static List<string> Restaurar(Proyecto proyecto, List<Historial> historiales, Dictionary<string, string> originales, List<string> borrados)
    {
        List<string> sinVolver = [];
        IEnumerable<string> nuevos = historiales
            .SelectMany(h => Directory.GetFiles(h.Carpeta, "*.cs"))
            .Where(a => !originales.ContainsKey(a))
            .Concat(new[] { Path.Combine(proyecto.Backend, "Hosts"), Path.Combine(proyecto.Backend, "Platform") }
                .Where(Directory.Exists)
                .SelectMany(c => Directory.EnumerateFiles(c, "*ModelSnapshot.cs", SearchOption.AllDirectories))
                .Where(s => !EsSalida(proyecto, s)))
            .ToList();
        foreach (string nuevo in nuevos)
        {
            try
            {
                File.Delete(nuevo);
            }
            catch (IOException)
            {
                sinVolver.Add(nuevo);
            }
        }

        foreach (string archivo in borrados)
        {
            try
            {
                File.Copy(originales[archivo], archivo, overwrite: true);
            }
            catch (Exception falla) when (falla is IOException or UnauthorizedAccessException)
            {
                sinVolver.Add(archivo);
            }
        }

        return sinVolver;
    }

    private static void CrearMigraciones(Proyecto proyecto, Dotnet dotnet, List<Historial> historiales)
    {
        dotnet.Compilar();
        foreach (Historial historial in historiales)
            dotnet.AgregarMigracion("InitialCreate", historial.Contexto, historial.Carpeta, historial.Espacio);

        if (historiales.All(h => h.AMano.Count == 0))
            return;

        dotnet.Compilar();
        foreach (Historial historial in historiales)
        {
            foreach (MigracionAMano migracion in historial.AMano)
            {
                dotnet.AgregarMigracion(migracion.Nombre, historial.Contexto, historial.Carpeta, historial.Espacio);
                string nueva = Directory.GetFiles(historial.Carpeta, $"*_{migracion.Nombre}.cs").Single();
                string texto = File.ReadAllText(nueva).ReplaceLineEndings("\n");
                string relativa = proyecto.Relativa(nueva);
                texto = ArchivoCSharp.ReemplazarCuerpo(texto, MigracionAMano.Up, migracion.CuerpoUp, relativa);
                texto = ArchivoCSharp.ReemplazarCuerpo(texto, MigracionAMano.Down, migracion.CuerpoDown, relativa);
                File.WriteAllText(nueva, texto);
            }
        }
    }

    private static bool EsSalida(Proyecto proyecto, string ruta) =>
        proyecto.Relativa(ruta).Split('/').Any(p => p is "bin" or "obj");

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex Sha();
}
