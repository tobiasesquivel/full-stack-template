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
        if (Directory.Exists(Path.Combine(proyecto.Raiz, ".git")) || File.Exists(Path.Combine(proyecto.Raiz, ".git")))
            throw new MoldeException($"{proyecto.Raiz} ya tiene git: inicializar corre una sola vez, en el proyecto recién creado con dotnet new fst");

        var dotnet = new Dotnet(proyecto, procesos);
        dotnet.RestaurarHerramientas();
        RehacerMigraciones(proyecto, dotnet, salida);
        dotnet.RegenerarWolverine();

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
        salida.WriteLine($"{nombre} quedó inicializado: primer commit desde {origen}.");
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

        foreach (Historial historial in historiales)
        {
            foreach (string archivo in Directory.GetFiles(historial.Carpeta, "*.cs"))
                File.Delete(archivo);

            salida.WriteLine($"borrado el historial de {historial.Contexto} ({proyecto.Relativa(historial.Carpeta)}); quedan {historial.AMano.Count} migraciones escritas a mano para rehacer");
        }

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
