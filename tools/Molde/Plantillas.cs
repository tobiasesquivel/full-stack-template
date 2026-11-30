using System.Reflection;

namespace Molde;

public static class Plantillas
{
    public static string Llenar(string plantilla, IReadOnlyDictionary<string, string> valores)
    {
        string texto = Leer(plantilla);
        foreach ((string clave, string valor) in valores)
            texto = texto.Replace("{{" + clave + "}}", valor, StringComparison.Ordinal);

        int resto = texto.IndexOf("{{", StringComparison.Ordinal);
        if (resto >= 0)
        {
            int fin = texto.IndexOf("}}", resto, StringComparison.Ordinal);
            string marcador = fin < 0 ? texto[resto..] : texto[resto..(fin + 2)];
            throw new MoldeException($"la plantilla {plantilla} dejó el marcador {marcador} sin valor");
        }

        return texto;
    }

    private static string Leer(string plantilla)
    {
        Assembly assembly = typeof(Plantillas).Assembly;
        string buscado = "Plantillas/" + plantilla + ".txt";
        string? recurso = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => string.Equals(n.Replace('\\', '/'), buscado, StringComparison.Ordinal));
        if (recurso is null)
            throw new MoldeException($"el molde no trae la plantilla {buscado}");

        using Stream stream = assembly.GetManifestResourceStream(recurso)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }
}
