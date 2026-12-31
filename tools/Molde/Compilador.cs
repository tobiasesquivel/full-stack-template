using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Molde;

public sealed partial class Compilador
{
    private const string Configuracion = "Molde";

    private static readonly Dictionary<string, string> ServidorLiviano = new(StringComparer.Ordinal)
    {
        ["DOTNET_GCHeapCount"] = "3",
        ["DOTNET_TieredPGO"] = "0",
    };

    private readonly Proyecto _proyecto;
    private readonly Procesos _procesos;
    private readonly string _carpeta;
    private readonly Receta _receta;

    private Compilador(Proyecto proyecto, Procesos procesos)
    {
        _proyecto = proyecto;
        _procesos = procesos;
        _carpeta = Path.Combine(proyecto.Backend, "obj", "molde");
        _receta = LeerReceta() ?? CrearReceta();
    }

    public Ensamblado Monolito => _receta.Monolito;

    public string Carpeta => _carpeta;

    public static Compilador Preparar(Proyecto proyecto, Procesos procesos)
    {
        var compilador = new Compilador(proyecto, procesos);
        foreach (Ensamblado biblioteca in compilador._receta.Bibliotecas)
            compilador.CompilarSiCambio(biblioteca);

        return compilador;
    }

    public void CompilarMonolito() => Compilar(_receta.Monolito);

    public void CompilarMonolitoSinAnalizar() => Compilar(_receta.Monolito, "-skipanalyzers+");

    public void CompilarPruebas()
    {
        if (_receta.Pruebas is { } pruebas)
            Compilar(pruebas);
    }

    private void CompilarSiCambio(Ensamblado ensamblado)
    {
        string sello = Path.Combine(_carpeta, $"{ensamblado.Nombre}.sello");
        string actual = Resumir(FuentesDe(ensamblado).Append(ensamblado.Opciones).Select(archivo =>
        {
            var info = new FileInfo(Path.Combine(ensamblado.Carpeta, archivo));
            return $"{archivo}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        }).Concat(ReferenciasDelProyecto(ensamblado)));
        if (File.Exists(ensamblado.Salida) && File.Exists(ensamblado.Referencia) && File.Exists(sello) && File.ReadAllText(sello) == actual)
            return;

        File.Delete(sello);
        Compilar(ensamblado);
        File.WriteAllText(sello, actual);
    }

    private IEnumerable<string> ReferenciasDelProyecto(Ensamblado ensamblado)
    {
        HashSet<string> propias = [.. _receta.Bibliotecas.Where(b => b != ensamblado).Select(b => Path.GetFullPath(b.Referencia))];
        return Entradas(ensamblado).Select(Path.GetFullPath).Where(propias.Contains).Select(Contenido);
    }

    private void Compilar(Ensamblado ensamblado, params string[] extras)
    {
        string respuesta = Path.Combine(_carpeta, $"{ensamblado.Nombre}.rsp");
        File.WriteAllLines(respuesta, File.ReadLines(ensamblado.Opciones).Concat(FuentesDe(ensamblado).Select(archivo => $"\"{archivo}\"")));
        (int codigo, string salida) = Csc(_receta.Csc, ensamblado.Carpeta, [$"@{respuesta}", .. extras]);
        if (codigo != 0)
            throw new MoldeException($"{_proyecto.Relativa(ensamblado.Proyecto)} no compila:\n{SoloErrores(salida)}");

        File.Copy(ensamblado.Compilado, ensamblado.Salida, overwrite: true);
    }

    private List<string> FuentesDe(Ensamblado ensamblado) =>
        Fuentes.Leer(_proyecto, ensamblado.Proyecto).Elegir(_proyecto.Archivos(".cs"));

    private (int Codigo, string Salida) Csc(string csc, string carpeta, params string[] argumentos) =>
        _procesos.Capturar(carpeta, ServidorLiviano, "dotnet", [csc, "-noconfig", $"-shared:{Servidor(csc)}", .. argumentos]);

    private static string Servidor(string csc) => $"molde-{Resumir([Environment.UserName, csc])[..16]}";

    private static string SoloErrores(string salida)
    {
        string[] errores = [.. salida.Split('\n').Select(linea => linea.TrimEnd()).Where(linea => LineaDeError().IsMatch(linea)).Distinct(StringComparer.Ordinal)];
        return errores.Length == 0 ? salida.Trim() : string.Join('\n', errores);
    }

    private Receta? LeerReceta()
    {
        string archivo = Path.Combine(_carpeta, "receta.json");
        if (!File.Exists(archivo))
            return null;

        Receta? receta = JsonSerializer.Deserialize<Receta>(File.ReadAllText(archivo));
        bool sirve = receta is not null
            && receta.Huella == Huella()
            && receta.Paquetes == Paquetes()
            && File.Exists(receta.Csc)
            && File.Exists(receta.Monolito.Arranque)
            && File.Exists(receta.Monolito.Dependencias)
            && Entradas(receta).All(File.Exists);
        return sirve ? receta : null;
    }

    private static IEnumerable<string> Entradas(Receta receta) =>
        receta.Bibliotecas.Append(receta.Monolito).Append(receta.Pruebas)
            .OfType<Ensamblado>()
            .SelectMany(Entradas)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> Entradas(Ensamblado ensamblado) => File.Exists(ensamblado.Opciones)
        ? File.ReadLines(ensamblado.Opciones)
            .Select(linea => ReferenciaOAnalizador().Match(linea))
            .Where(m => m.Success)
            .Select(m => Path.Combine(ensamblado.Carpeta, m.Groups[1].Value.Trim('"')))
        : [ensamblado.Opciones];

    private string Huella()
    {
        IEnumerable<string> archivos = _proyecto.Archivos(".csproj", ".props", ".targets", ".editorconfig", ".globalconfig", ".txt")
            .Concat(ArchivosDeDune())
            .Concat(new[] { "global.json", "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", ".editorconfig", "nuget.config" }
                .Select(nombre => Path.Combine(_proyecto.Raiz, nombre))
                .Where(File.Exists));
        return Resumir(archivos
            .Select(Contenido)
            .Prepend($"{_proyecto.Raiz}|{typeof(Compilador).Module.ModuleVersionId}"));
    }

    private string Paquetes() => Resumir(_proyecto.Archivos(".csproj")
        .Select(proyecto => Path.Combine(Path.GetDirectoryName(proyecto)!, "obj", "project.assets.json"))
        .Where(File.Exists)
        .Select(Contenido));

    private string Contenido(string archivo) =>
        $"{_proyecto.Relativa(archivo)}|{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(archivo)))}";

    private IEnumerable<string> ArchivosDeDune()
    {
        string dune = Path.Combine(_proyecto.Raiz, "dune");
        return Directory.Exists(dune) ? Fuentes.Archivos(dune, ".cs", ".csproj", ".props", ".targets", ".txt") : [];
    }

    private static string Resumir(IEnumerable<string> partes) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', partes))));

    private Receta CrearReceta()
    {
        string huella = Huella();
        if (Directory.Exists(_carpeta))
            Directory.Delete(_carpeta, recursive: true);

        string captura = Directory.CreateDirectory(Path.Combine(_carpeta, "captura")).FullName;
        foreach (string proyecto in _proyecto.Archivos(".csproj"))
        {
            string anterior = Path.Combine(Path.GetDirectoryName(proyecto)!, "obj", Configuracion);
            if (Directory.Exists(anterior))
                Directory.Delete(anterior, recursive: true);
        }

        string targets = Path.Combine(_carpeta, "Captura.targets");
        File.WriteAllText(targets, Plantillas.Recurso("Captura.targets"));
        _procesos.Correr(
            _proyecto.Raiz, "dotnet", "build", _proyecto.Pruebas ?? _proyecto.Monolito, "-c", Configuracion, "-nologo", "-v", "q", "-clp:NoSummary;ErrorsOnly",
            "-p:RunAnalyzers=false", "-p:ProvideCommandLineArgs=true", $"-p:MoldeCaptura={captura}", $"-p:CustomAfterMicrosoftCommonTargets={targets}");

        string csc = string.Empty;
        List<Ensamblado> ensamblados = [];
        foreach (string carpeta in Directory.GetDirectories(captura).OrderBy(c => File.GetLastWriteTimeUtc(Path.Combine(c, "argumentos"))))
        {
            Dictionary<string, string> propiedades = File.ReadAllLines(Path.Combine(carpeta, "propiedades"))
                .Select(linea => linea.Split('=', 2))
                .ToDictionary(partes => partes[0], partes => partes[1], StringComparer.Ordinal);
            csc = Path.Combine(propiedades["Roslyn"], "bincore", "csc.dll");
            ensamblados.Add(Capturado(propiedades, File.ReadAllLines(Path.Combine(carpeta, "argumentos")), csc));
        }

        Ensamblado monolito = Unico(ensamblados, _proyecto.Monolito);
        Ensamblado? pruebas = _proyecto.Pruebas is null ? null : Unico(ensamblados, _proyecto.Pruebas);
        string corrida = Path.GetDirectoryName(monolito.Salida)!;
        List<Ensamblado> bibliotecas = [.. ensamblados
            .Where(e => e != monolito && e != pruebas)
            .Select(e => Path.Combine(corrida, Path.GetFileName(e.Salida)) is var copia && File.Exists(copia) ? e with { Salida = copia } : e)];
        foreach (Ensamblado ensamblado in bibliotecas.Append(monolito).Append(pruebas).OfType<Ensamblado>())
            File.AppendAllLines(ensamblado.Opciones, [$"/refout:\"{ensamblado.Referencia}\""]);

        var receta = new Receta(huella, Paquetes(), csc, bibliotecas, monolito, pruebas);
        File.WriteAllText(Path.Combine(_carpeta, "receta.json"), JsonSerializer.Serialize(receta));
        return receta;
    }

    private Ensamblado Unico(List<Ensamblado> ensamblados, string proyecto) =>
        ensamblados.SingleOrDefault(e => Path.GetFullPath(e.Proyecto).Equals(Path.GetFullPath(proyecto), StringComparison.OrdinalIgnoreCase))
        ?? throw new MoldeException($"MSBuild no informó cómo compila {_proyecto.Relativa(proyecto)}");

    private Ensamblado Capturado(Dictionary<string, string> propiedades, string[] argumentos, string csc)
    {
        string proyecto = propiedades["Proyecto"];
        string carpeta = Path.GetDirectoryName(proyecto)!;
        string nombre = Path.GetFileNameWithoutExtension(proyecto);
        string opciones = Path.Combine(_carpeta, $"{nombre}.opciones");
        var ensamblado = new Ensamblado(
            proyecto, propiedades["Compilado"], propiedades["Salida"], propiedades["Referencia"], propiedades["Espacio"], propiedades["Dependencias"], propiedades["Arranque"], opciones);

        ILookup<bool, string> partes = argumentos.Where(a => a.Length > 0).ToLookup(a => Opcion().IsMatch(a));
        string obj = Path.Combine(carpeta, "obj") + Path.DirectorySeparatorChar;
        ILookup<bool, string> fuentes = partes[false].Select(fuente => fuente.Trim('"')).ToLookup(fuente =>
        {
            string completa = Path.GetFullPath(Path.Combine(carpeta, fuente));
            return _proyecto.CarpetasDeCodigo.Any(raiz => completa.StartsWith(raiz + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) && !completa.StartsWith(obj, StringComparison.OrdinalIgnoreCase);
        });
        ExigirMismasFuentes(ensamblado, fuentes[true]);

        List<string> lineas = [.. partes[true].Where(a => !DeSalida().IsMatch(a)), .. fuentes[false].Select(fuente => $"\"{fuente}\"")];
        File.WriteAllLines(opciones, lineas);
        string config = Path.Combine(_carpeta, $"{nombre}.globalconfig");
        (string reglas, IReadOnlyList<string> quedan) = SoloLosQueDanError(ensamblado, lineas, csc);
        File.WriteAllText(config, reglas);
        File.WriteAllLines(opciones, quedan.Append($"/analyzerconfig:\"{config}\""));
        return ensamblado;
    }

    private (string Reglas, IReadOnlyList<string> Opciones) SoloLosQueDanError(Ensamblado ensamblado, List<string> opciones, string csc)
    {
        string vacio = Path.Combine(ensamblado.Carpeta, "obj", Configuracion, "Vacio.cs");
        string sarif = Path.Combine(_carpeta, $"{ensamblado.Nombre}.sarif");
        File.WriteAllText(vacio, string.Empty);
        (int codigo, string salida) = Csc(
            csc, ensamblado.Carpeta, $"@{ensamblado.Opciones}", "-target:library", $"-errorlog:{sarif},version=2.1", vacio);
        if (codigo != 0 && !Analizadores.SoloSeQuejanLasReglas(salida))
            throw new MoldeException($"el compilador no pudo listar los analizadores de {_proyecto.Relativa(ensamblado.Proyecto)}:\n{salida}");

        const string comoError = "/warnaserror+:";
        HashSet<string> tratadasComoError = [.. opciones
            .Where(a => a.StartsWith(comoError, StringComparison.Ordinal))
            .SelectMany(a => a[comoError.Length..].Trim('"').Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))];
        return Analizadores.SoloLosQueDanError(File.ReadAllText(sarif), tratadasComoError, opciones);
    }

    private void ExigirMismasFuentes(Ensamblado ensamblado, IEnumerable<string> deMSBuild)
    {
        HashSet<string> distintas = new(deMSBuild, StringComparer.OrdinalIgnoreCase);
        distintas.SymmetricExceptWith(FuentesDe(ensamblado));
        if (distintas.Count > 0)
            throw new MoldeException($"el molde y MSBuild no eligen los mismos archivos para {_proyecto.Relativa(ensamblado.Proyecto)} ({string.Join(", ", distintas.Take(5))}): el .csproj usa una forma de <Compile> que Fuentes.cs no conoce");
    }

    [GeneratedRegex(@"^/[A-Za-z0-9]+([:+-].*)?$")]
    private static partial Regex Opcion();

    [GeneratedRegex(@"^/(noconfig|skipanalyzers|refout|errorlog|debug|pdb|embed|sourcelink)\b")]
    private static partial Regex DeSalida();

    [GeneratedRegex(@"^/(?:reference|analyzer):(?:\w+=)?(.+)$")]
    private static partial Regex ReferenciaOAnalizador();

    [GeneratedRegex(@"\berror [A-Za-z]+\d+:")]
    private static partial Regex LineaDeError();
}
