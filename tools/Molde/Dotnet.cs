namespace Molde;

public sealed class Dotnet
{
    private readonly Proyecto _proyecto;
    private readonly Procesos _procesos;

    public Dotnet(Proyecto proyecto, Procesos procesos)
    {
        _proyecto = proyecto;
        _procesos = procesos;
    }

    public void RestaurarHerramientas() => _procesos.Correr(_proyecto.Raiz, "dotnet", "tool", "restore");

    public void Compilar() => _procesos.Correr(_proyecto.Raiz, "dotnet", "build", _proyecto.Monolito, "-nologo", "-v", "q");

    public void CompilarConPruebas() =>
        _procesos.Correr(_proyecto.Raiz, "dotnet", "build", _proyecto.Pruebas ?? _proyecto.Monolito, "-nologo", "-v", "q");

    public bool TieneCambiosPendientes(string contexto)
    {
        (int codigo, string salida) = _procesos.Capturar(_proyecto.Raiz, "dotnet", [.. Ef("has-pending-model-changes", contexto, _proyecto.Monolito)]);
        if (codigo == 0)
            return false;

        if (salida.Contains("Changes have been made", StringComparison.Ordinal))
            return true;

        throw new MoldeException($"`dotnet ef migrations has-pending-model-changes --context {contexto}` falló:\n{salida}");
    }

    public void AgregarMigracion(string nombre, string contexto, string carpeta, string espacio)
    {
        string destino = _proyecto.ProyectoDeMigraciones(carpeta);
        string carpetaDelDestino = Path.GetDirectoryName(destino)!;
        string salida = Path.GetRelativePath(carpetaDelDestino, carpeta);
        _procesos.Correr(_proyecto.Raiz, "dotnet", [.. Ef("add", contexto, destino, nombre), "--output-dir", salida, "--namespace", espacio]);
        MoverSnapshot(contexto, carpeta, carpetaDelDestino);
    }

    public void RegenerarWolverine(bool compilar) =>
        _procesos.Correr(_proyecto.Raiz, "dotnet", compilar
            ? ["run", "--project", _proyecto.Monolito, "--", "codegen", "write"]
            : ["run", "--project", _proyecto.Monolito, "--no-build", "--", "codegen", "write"]);

    private IEnumerable<string> Ef(string accion, string contexto, string destino, params string[] nombre) =>
    [
        "tool", "run", "dotnet-ef", "migrations", accion, .. nombre, "--no-build",
        "--context", contexto,
        "--project", destino,
        "--startup-project", _proyecto.Monolito,
    ];

    private void MoverSnapshot(string contexto, string carpeta, string carpetaDelDestino)
    {
        string nombre = $"{contexto}ModelSnapshot.cs";
        string destino = Path.Combine(carpeta, nombre);
        foreach (string encontrado in Directory.EnumerateFiles(carpetaDelDestino, nombre, SearchOption.AllDirectories))
        {
            string relativa = Path.GetRelativePath(carpetaDelDestino, encontrado).Replace('\\', '/');
            if (relativa.StartsWith("bin/", StringComparison.Ordinal) || relativa.StartsWith("obj/", StringComparison.Ordinal))
                continue;

            File.Move(encontrado, destino, overwrite: true);
            BorrarCarpetasVacias(Path.GetDirectoryName(encontrado)!, carpetaDelDestino);
        }

        if (!File.Exists(destino))
            throw new MoldeException($"dotnet ef no dejó {nombre} ni en {_proyecto.Relativa(carpeta)} ni en {_proyecto.Relativa(carpetaDelDestino)}");
    }

    private static void BorrarCarpetasVacias(string carpeta, string limite)
    {
        for (DirectoryInfo? actual = new(carpeta);
             actual is not null && actual.FullName.Length > limite.Length && !actual.EnumerateFileSystemInfos().Any();
             actual = actual.Parent)
        {
            actual.Delete();
        }
    }
}
