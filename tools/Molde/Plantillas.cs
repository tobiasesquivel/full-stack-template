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

    public static bool Existe(string plantilla) => Recurso(plantilla) is not null;

    private static string? Recurso(string plantilla) =>
        typeof(Plantillas).Assembly.GetManifestResourceNames()
            .FirstOrDefault(n => string.Equals(n.Replace('\\', '/'), "Plantillas/" + plantilla + ".txt", StringComparison.Ordinal));

    private static string Leer(string plantilla)
    {
        Assembly assembly = typeof(Plantillas).Assembly;
        string recurso = Recurso(plantilla) ?? throw new MoldeException($"el molde no trae la plantilla Plantillas/{plantilla}.txt");

        using Stream stream = assembly.GetManifestResourceStream(recurso)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }
}
