namespace Molde;

public sealed class Respaldo
{
    private readonly Proyecto _proyecto;
    private readonly IReadOnlyList<string> _carpetas;
    private readonly Dictionary<string, byte[]> _archivos;
    private readonly HashSet<string> _snapshots;

    private Respaldo(Proyecto proyecto, IReadOnlyList<string> carpetas, Dictionary<string, byte[]> archivos, HashSet<string> snapshots)
    {
        _proyecto = proyecto;
        _carpetas = carpetas;
        _archivos = archivos;
        _snapshots = snapshots;
    }

    public static Respaldo DeLaSalidaDeHerramientas(Proyecto proyecto, IEnumerable<string> features)
    {
        string[] carpetas =
        [
            Path.Combine(proyecto.CarpetaDelMonolito, "Internal", "Generated"),
            .. features.Distinct(StringComparer.Ordinal).Select(f => Path.Combine(proyecto.Feature(f), "Persistence", "Migrations")),
        ];
        var archivos = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (string archivo in carpetas.Where(Directory.Exists).SelectMany(c => Directory.EnumerateFiles(c, "*", SearchOption.AllDirectories)))
            archivos[archivo] = File.ReadAllBytes(archivo);

        return new Respaldo(proyecto, carpetas, archivos, [.. SnapshotsSueltos(proyecto)]);
    }

    public void Restaurar()
    {
        foreach (string carpeta in _carpetas.Where(Directory.Exists))
        {
            foreach (string nuevo in Directory.EnumerateFiles(carpeta, "*", SearchOption.AllDirectories).Where(a => !_archivos.ContainsKey(a)).ToList())
                File.Delete(nuevo);
        }

        foreach ((string archivo, byte[] contenido) in _archivos)
        {
            if (File.Exists(archivo) && File.ReadAllBytes(archivo).AsSpan().SequenceEqual(contenido))
                continue;

            Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
            File.WriteAllBytes(archivo, contenido);
        }

        foreach (string suelto in SnapshotsSueltos(_proyecto).Where(s => !_snapshots.Contains(s)).ToList())
            File.Delete(suelto);
    }

    private static IEnumerable<string> SnapshotsSueltos(Proyecto proyecto) =>
        Directory.EnumerateFiles(proyecto.CarpetaDelMonolito, "*ModelSnapshot.cs", SearchOption.AllDirectories)
            .Where(a => !proyecto.Relativa(a).Split('/').Any(p => p is "bin" or "obj"));
}
