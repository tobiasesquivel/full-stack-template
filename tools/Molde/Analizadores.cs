using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Molde;

public static partial class Analizadores
{
    private const string PrefijoDeEstilo = "IDE";

    private static readonly string[] Niveles = ["none", "note", "warning", "error"];

    public static bool SoloSeQuejanLasReglas(string salida)
    {
        MatchCollection errores = Error().Matches(salida);
        return errores.Count > 0 && errores.All(error => !error.Groups[1].Value.StartsWith("CS", StringComparison.Ordinal) && error.Groups[1].Value != "AD0001");
    }

    public static (string Config, IReadOnlyList<string> Opciones) SoloLosQueDanError(string sarif, IReadOnlySet<string> tratadasComoError, IReadOnlyList<string> opciones)
    {
        using JsonDocument documento = JsonDocument.Parse(sarif);
        JsonElement corrida = documento.RootElement.GetProperty("runs")[0];
        var configuradas = new Dictionary<string, string>(StringComparer.Ordinal);
        if (corrida.GetProperty("invocations")[0].TryGetProperty("ruleConfigurationOverrides", out JsonElement cambios))
        {
            foreach (JsonElement cambio in cambios.EnumerateArray())
            {
                string id = cambio.GetProperty("descriptor").GetProperty("id").GetString()!;
                configuradas[id] = Mayor(configuradas.GetValueOrDefault(id), Nivel(cambio.GetProperty("configuration")));
            }
        }

        var niveles = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonElement regla in corrida.GetProperty("tool").GetProperty("driver").GetProperty("rules").EnumerateArray())
        {
            string id = regla.GetProperty("id").GetString()!;
            string nivel = configuradas.GetValueOrDefault(id)
                ?? (regla.TryGetProperty("defaultConfiguration", out JsonElement inicial) ? Nivel(inicial) : "warning");
            niveles[id] = Mayor(niveles.GetValueOrDefault(id), nivel);
        }

        if (niveles.Count == 0)
            throw new MoldeException("el compilador no informó ninguna regla de los analizadores: el molde no puede saber cuáles dan error");

        bool elEstiloDaError = false;
        var config = new StringBuilder("is_global = true\nglobal_level = 1000\n");
        foreach ((string id, string nivel) in niveles)
        {
            bool daError = nivel == "error" || (nivel == "warning" && tratadasComoError.Contains(id));
            elEstiloDaError |= daError && id.StartsWith(PrefijoDeEstilo, StringComparison.Ordinal);
            config.Append("dotnet_diagnostic.").Append(id).Append(".severity = ").Append(daError ? nivel : "none").Append('\n');
        }

        return (config.ToString(), elEstiloDaError ? opciones : [.. opciones.Where(opcion => !EsDeEstilo(opcion))]);
    }

    private static bool EsDeEstilo(string opcion) =>
        opcion.StartsWith("/analyzer:", StringComparison.Ordinal) && opcion.Replace('\\', '/').Contains("/codestyle/", StringComparison.Ordinal);

    private static string Mayor(string? uno, string otro) =>
        uno is not null && Array.IndexOf(Niveles, uno) > Array.IndexOf(Niveles, otro) ? uno : otro;

    private static string Nivel(JsonElement configuracion)
    {
        if (configuracion.TryGetProperty("enabled", out JsonElement prendida) && !prendida.GetBoolean())
            return "none";

        return configuracion.TryGetProperty("level", out JsonElement nivel) ? nivel.GetString()! : "warning";
    }

    [GeneratedRegex(@"\berror ([A-Za-z]+\d+):")]
    private static partial Regex Error();
}
