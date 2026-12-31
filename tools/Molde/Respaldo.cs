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

    public IReadOnlyList<string> Restaurar()
    {
        List<string> sinVolver = [];
        void Intentar(string archivo, Action accion)
        {
            try
            {
                accion();
            }
            catch (Exception falla) when (falla is IOException or UnauthorizedAccessException)
            {
                sinVolver.Add(archivo);
            }
        }

        foreach ((string carpeta, string nombre, string contexto, byte[]? snapshot, HashSet<string> sueltos, HashSet<string> previas) in Enumerable.Reverse(_migraciones))
        {
            foreach (string creada in Migraciones(carpeta, nombre).Where(m => !previas.Contains(m)).ToList())
                Intentar(creada, () => File.Delete(creada));

            string archivo = Path.Combine(carpeta, $"{contexto}ModelSnapshot.cs");
            Intentar(archivo, () =>
            {
                if (snapshot is not null)
                    File.WriteAllBytes(archivo, snapshot);
                else if (File.Exists(archivo))
                    File.Delete(archivo);
            });

            if (snapshot is null && previas.Count == 0 && Directory.Exists(carpeta) && !Directory.EnumerateFileSystemEntries(carpeta).Any())
                Intentar(carpeta, () => Directory.Delete(carpeta));

            foreach (string suelto in Sueltos(contexto).Where(s => !sueltos.Contains(s)).ToList())
                Intentar(suelto, () => File.Delete(suelto));
        }

        if (_generado is null)
            return sinVolver;

        foreach (string nuevo in Directory.Exists(Generado) ? Directory.EnumerateFiles(Generado, "*", SearchOption.AllDirectories).Where(a => !_generado.ContainsKey(a)).ToList() : [])
            Intentar(nuevo, () => File.Delete(nuevo));

        foreach ((string archivo, byte[] contenido) in _generado)
        {
            Intentar(archivo, () =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
                File.WriteAllBytes(archivo, contenido);
            });
        }

        return sinVolver;
    }

    private static IEnumerable<string> Migraciones(string carpeta, string nombre) =>
        Directory.Exists(carpeta)
            ? Directory.GetFiles(carpeta, $"*_{nombre}.cs").Concat(Directory.GetFiles(carpeta, $"*_{nombre}.Designer.cs"))
            : [];

    private IEnumerable<string> Sueltos(string contexto) =>
        Directory.EnumerateFiles(_proyecto.CarpetaDelMonolito, $"{contexto}ModelSnapshot.cs", SearchOption.AllDirectories)
            .Where(a => !_proyecto.Relativa(a).Split('/').Any(p => p is "bin" or "obj"));
}
