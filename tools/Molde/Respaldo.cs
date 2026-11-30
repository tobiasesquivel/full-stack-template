namespace Molde;

public sealed class Respaldo
{
    private readonly Proyecto _proyecto;
    private readonly List<(string Carpeta, string Nombre, string Contexto, byte[]? Snapshot, HashSet<string> Sueltos, HashSet<string> Previas)> _migraciones = [];
    private Dictionary<string, byte[]>? _generado;

    public Respaldo(Proyecto proyecto)
    {
        _proyecto = proyecto;
    }

    private string Generado => Path.Combine(_proyecto.CarpetaDelMonolito, "Internal", "Generated");

    public void AntesDeMigrar(string carpeta, string nombre, string contexto)
    {
        string snapshot = Path.Combine(carpeta, $"{contexto}ModelSnapshot.cs");
        _migraciones.Add((carpeta, nombre, contexto, File.Exists(snapshot) ? File.ReadAllBytes(snapshot) : null, [.. Sueltos(contexto)], [.. Migraciones(carpeta, nombre)]));
    }

    public void AntesDeRegenerarWolverine()
    {
        _generado = Directory.Exists(Generado)
            ? Directory.EnumerateFiles(Generado, "*", SearchOption.AllDirectories).ToDictionary(a => a, File.ReadAllBytes, StringComparer.OrdinalIgnoreCase)
            : [];
    }

    public void Restaurar()
    {
        foreach ((string carpeta, string nombre, string contexto, byte[]? snapshot, HashSet<string> sueltos, HashSet<string> previas) in Enumerable.Reverse(_migraciones))
        {
            foreach (string creada in Migraciones(carpeta, nombre).Where(m => !previas.Contains(m)).ToList())
                File.Delete(creada);

            string archivo = Path.Combine(carpeta, $"{contexto}ModelSnapshot.cs");
            if (snapshot is null)
                File.Delete(archivo);
            else
                File.WriteAllBytes(archivo, snapshot);

            if (snapshot is null && previas.Count == 0 && Directory.Exists(carpeta) && !Directory.EnumerateFileSystemEntries(carpeta).Any())
                Directory.Delete(carpeta);

            foreach (string suelto in Sueltos(contexto).Where(s => !sueltos.Contains(s)).ToList())
                File.Delete(suelto);
        }

        if (_generado is null)
            return;

        foreach (string nuevo in Directory.Exists(Generado) ? Directory.EnumerateFiles(Generado, "*", SearchOption.AllDirectories).Where(a => !_generado.ContainsKey(a)).ToList() : [])
            File.Delete(nuevo);

        foreach ((string archivo, byte[] contenido) in _generado)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
            File.WriteAllBytes(archivo, contenido);
        }
    }

    private static IEnumerable<string> Migraciones(string carpeta, string nombre) =>
        Directory.Exists(carpeta)
            ? Directory.GetFiles(carpeta, $"*_{nombre}.cs").Concat(Directory.GetFiles(carpeta, $"*_{nombre}.Designer.cs"))
            : [];

    private IEnumerable<string> Sueltos(string contexto) =>
        Directory.EnumerateFiles(_proyecto.CarpetaDelMonolito, $"{contexto}ModelSnapshot.cs", SearchOption.AllDirectories)
            .Where(a => !_proyecto.Relativa(a).Split('/').Any(p => p is "bin" or "obj"));
}
