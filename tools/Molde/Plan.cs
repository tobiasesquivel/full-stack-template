using System.Text;

namespace Molde;

public sealed class Plan
{
    private static readonly UTF8Encoding SinBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly UTF8Encoding ConBom = new(encoderShouldEmitUTF8Identifier: true);

    private readonly Proyecto _proyecto;
    private readonly Dictionary<string, string> _contenidos = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _nuevos = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _conBom = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _orden = [];

    public Plan(Proyecto proyecto)
    {
        _proyecto = proyecto;
    }

    public Proyecto Proyecto => _proyecto;

    public bool Existe(string ruta) => _contenidos.ContainsKey(ruta) || File.Exists(ruta);

    public void Crear(string ruta, string contenido)
    {
        if (Existe(ruta))
            throw new MoldeException($"ya existe {_proyecto.Relativa(ruta)}; el molde no pisa archivos");

        _contenidos[ruta] = contenido;
        _nuevos.Add(ruta);
        _orden.Add(ruta);
    }

    public string Leer(string ruta)
    {
        if (_contenidos.TryGetValue(ruta, out string? contenido))
            return contenido;

        if (!File.Exists(ruta))
            throw new MoldeException($"no existe {_proyecto.Relativa(ruta)}");

        byte[] bytes = File.ReadAllBytes(ruta);
        if (bytes.AsSpan().StartsWith(ConBom.Preamble))
            _conBom.Add(ruta);

        return SinBom.GetString(bytes).TrimStart('﻿').ReplaceLineEndings("\n");
    }

    public void Editar(string ruta, Func<string, string> cambio)
    {
        string antes = Leer(ruta);
        string despues = cambio(antes);
        if (despues == antes)
            return;

        if (!_contenidos.ContainsKey(ruta))
            _orden.Add(ruta);

        _contenidos[ruta] = despues;
    }

    public IReadOnlyList<string> Rutas => _orden;

    public void Escribir(TextWriter salida)
    {
        foreach (string ruta in _orden)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
            File.WriteAllText(ruta, _contenidos[ruta], _conBom.Contains(ruta) ? ConBom : SinBom);
            salida.WriteLine($"{(_nuevos.Contains(ruta) ? "creado " : "editado")} {_proyecto.Relativa(ruta)}");
        }
    }
}
