namespace Molde;

public sealed class Respaldo
{
    private readonly Proyecto _proyecto;
    private readonly IReadOnlyList<string> _raices;
    private readonly Dictionary<string, byte[]> _archivos;

    private Respaldo(Proyecto proyecto, IReadOnlyList<string> raices, Dictionary<string, byte[]> archivos)
    {
        _proyecto = proyecto;
        _raices = raices;
        _archivos = archivos;
    }

    public static Respaldo Tomar(Proyecto proyecto)
    {
        string[] raices = [Path.Combine(proyecto.Backend, "Features"), proyecto.CarpetaDelMonolito];
        var archivos = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (string archivo in Archivos(proyecto, raices))
            archivos[archivo] = File.ReadAllBytes(archivo);

        return new Respaldo(proyecto, raices, archivos);
    }

    public void Restaurar()
    {
        foreach (string actual in Archivos(_proyecto, _raices).Where(a => !_archivos.ContainsKey(a)).ToList())
        {
            File.Delete(actual);
            BorrarCarpetasVacias(Path.GetDirectoryName(actual)!);
        }

        foreach ((string archivo, byte[] contenido) in _archivos)
        {
            if (File.Exists(archivo) && File.ReadAllBytes(archivo).AsSpan().SequenceEqual(contenido))
                continue;

            Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
            File.WriteAllBytes(archivo, contenido);
        }
    }

    private static IEnumerable<string> Archivos(Proyecto proyecto, IEnumerable<string> raices) =>
        raices
            .Where(Directory.Exists)
            .SelectMany(r => Directory.EnumerateFiles(r, "*", SearchOption.AllDirectories))
            .Where(a => !proyecto.Relativa(a).Split('/').Any(p => p is "bin" or "obj"));

    private void BorrarCarpetasVacias(string carpeta)
    {
        for (DirectoryInfo? actual = new(carpeta);
             actual is not null && !_raices.Any(r => string.Equals(Path.GetFullPath(r).TrimEnd('\\', '/'), actual.FullName.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) && actual.Exists && !actual.EnumerateFileSystemInfos().Any();
             actual = actual.Parent)
        {
            actual.Delete();
        }
    }
}
