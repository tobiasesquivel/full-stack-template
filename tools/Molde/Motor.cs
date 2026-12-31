using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Molde;

public sealed class Motor : IDisposable
{
    public const string Comando = "motor";

    private readonly Proyecto _proyecto;
    private readonly Ensamblado _monolito;
    private readonly string _carpeta;
    private readonly Process _proceso;
    private readonly Task<string> _salida;
    private readonly Task<string> _errores;

    private Motor(Proyecto proyecto, Ensamblado monolito, string carpeta, Process proceso)
    {
        _proyecto = proyecto;
        _monolito = monolito;
        _carpeta = carpeta;
        _proceso = proceso;
        _salida = proceso.StandardOutput.ReadToEndAsync();
        _errores = proceso.StandardError.ReadToEndAsync();
    }

    private string Generado => Path.Combine(_carpeta, "generado");

    public static Motor Arrancar(Proyecto proyecto, Procesos procesos, Compilador compilador, bool migra)
    {
        Ensamblado monolito = compilador.Monolito;
        Process proceso = procesos.Arrancar(
            proyecto.CarpetaDelMonolito,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Development",
                ["DOTNET_gcServer"] = "0",
                ["DOTNET_GCgen0size"] = "0x4000000",
                ["DOTNET_TieredPGO"] = "0",
            },
            "dotnet",
            "exec", "--depsfile", DependenciasSinElMonolito(monolito), "--runtimeconfig", monolito.Arranque, typeof(Motor).Assembly.Location,
            Comando, compilador.Carpeta, migra ? "migracion" : "wolverine");
        return new Motor(proyecto, monolito, compilador.Carpeta, proceso);
    }

    public IReadOnlyList<string> Correr(IReadOnlyList<PedidoDeMigracion> migraciones)
    {
        string pedido = Path.Combine(_carpeta, "pedido.json");
        string respuesta = Path.Combine(_carpeta, "migrados.json");
        if (Directory.Exists(Generado))
            Directory.Delete(Generado, recursive: true);

        File.Delete(respuesta);
        File.WriteAllText(pedido, JsonSerializer.Serialize(new PedidoAlMotor(_proyecto.Nombre, _monolito.Salida, _monolito.Espacio, _proyecto.CarpetaDelMonolito, migraciones, Generado, respuesta)));
        try
        {
            _proceso.StandardInput.WriteLine(pedido);
        }
        catch (IOException)
        {
        }

        _proceso.WaitForExit();
        if (_proceso.ExitCode != 0 || !File.Exists(respuesta))
            throw new MoldeException($"el monolito compiló, pero no se pudo generar la migración o el código de Wolverine:\n{(_salida.GetAwaiter().GetResult() + _errores.GetAwaiter().GetResult()).Trim()}");

        return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(respuesta))!;
    }

    private static string DependenciasSinElMonolito(Ensamblado monolito)
    {
        string archivo = Path.Combine(Path.GetDirectoryName(monolito.Dependencias)!, "molde.deps.json");
        if (File.Exists(archivo) && File.GetLastWriteTimeUtc(archivo) > File.GetLastWriteTimeUtc(monolito.Dependencias))
            return archivo;

        JsonNode dependencias = JsonNode.Parse(File.ReadAllText(monolito.Dependencias))!;
        string biblioteca = Path.GetFileName(monolito.Salida);
        foreach ((string _, JsonNode? destino) in dependencias["targets"]!.AsObject())
        {
            foreach ((string _, JsonNode? paquete) in destino!.AsObject())
                (paquete!["runtime"] as JsonObject)?.Remove(biblioteca);
        }

        File.WriteAllText(archivo, dependencias.ToJsonString());
        return archivo;
    }

    public void Dispose()
    {
        if (!_proceso.HasExited)
        {
            _proceso.Kill(entireProcessTree: true);
            _proceso.WaitForExit();
        }

        _proceso.Dispose();
    }

    public void GuardarWolverine()
    {
        foreach (string archivo in Directory.EnumerateFiles(Generado, "*", SearchOption.AllDirectories))
        {
            string destino = Path.Combine(_proyecto.CarpetaDelMonolito, Path.GetRelativePath(Generado, archivo));
            string codigo = SinRetornos(archivo);
            if (File.Exists(destino) && SinRetornos(destino) == codigo)
                continue;

            Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
            File.WriteAllText(destino, codigo);
        }
    }

    private static string SinRetornos(string archivo) => File.ReadAllText(archivo).Replace("\r\n", "\n", StringComparison.Ordinal);
}
