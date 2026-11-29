using System.Text.RegularExpressions;

namespace Molde;

public sealed partial record Historial(string Contexto, string Carpeta, string Espacio, IReadOnlyList<MigracionAMano> AMano)
{
    public static Historial Leer(Proyecto proyecto, string snapshot)
    {
        string texto = File.ReadAllText(snapshot);
        string relativa = proyecto.Relativa(snapshot);
        Match contexto = AtributoDeContexto().Match(texto);
        Match espacio = LineaDeEspacio().Match(texto);
        if (!contexto.Success || !espacio.Success)
            throw new MoldeException($"{relativa} no parece un snapshot de EF: le falta [DbContext(typeof(...))] o el namespace");

        string carpeta = Path.GetDirectoryName(snapshot)!;
        List<MigracionAMano> aMano = [.. Directory.GetFiles(carpeta, "*.cs")
            .Where(a => Migracion().IsMatch(Path.GetFileName(a)))
            .Order(StringComparer.Ordinal)
            .Select(a => MigracionAMano.Leer(a, proyecto.Relativa(a)))
            .OfType<MigracionAMano>()];
        return new Historial(contexto.Groups[1].Value, carpeta, espacio.Groups[1].Value, aMano);
    }

    [GeneratedRegex(@"\[DbContext\(typeof\(([\w.]+)\)\)\]")]
    private static partial Regex AtributoDeContexto();

    [GeneratedRegex(@"^namespace\s+([\w.]+)", RegexOptions.Multiline)]
    private static partial Regex LineaDeEspacio();

    [GeneratedRegex(@"^\d{14}_\w+(?<!\.Designer)\.cs$")]
    private static partial Regex Migracion();
}
