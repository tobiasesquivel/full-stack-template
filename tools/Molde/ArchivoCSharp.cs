using System.Text.RegularExpressions;

namespace Molde;

public static partial class ArchivoCSharp
{
    public const string AddServices = "public void AddServices(IServiceCollection ";
    public const string MapEndpoints = "public void MapEndpoints(RouteGroupBuilder ";
    public const string OnModelCreating = "protected override void OnModelCreating(ModelBuilder ";

    public static string Parametro(string texto, string prefijo, string archivo, string? lineaParaPegar = null)
    {
        MatchCollection firmas = Regex.Matches(texto, Regex.Escape(prefijo) + @"(\w+)\)");
        if (firmas.Count != 1)
            throw new MoldeException($"en {archivo} esperaba un solo `{prefijo}<parámetro>)`{AMano(lineaParaPegar)}");

        return firmas[0].Groups[1].Value;
    }

    public static string InsertarAlFinalDelMetodo(string texto, string firma, string linea, string archivo, string? separarDespuesDe = null)
    {
        (int apertura, int cierre) = Cuerpo(texto, firma, archivo, linea);
        string cuerpo = texto[(apertura + 1)..cierre];
        if (cuerpo.Split('\n').Any(l => l.Trim() == linea.Trim()))
            return texto;

        int inicioDeLinea = texto.LastIndexOf('\n', cierre) + 1;
        string sangria = texto[inicioDeLinea..cierre];
        if (sangria.Trim().Length != 0)
            throw new MoldeException($"en {archivo}, la llave que cierra `{firma}` no está sola en su línea; agregá a mano esta línea al final de ese método:\n    {linea}");

        string? ultima = cuerpo.Split('\n').LastOrDefault(l => l.Trim().Length > 0);
        bool separar = separarDespuesDe is not null && ultima is not null && ultima.Contains(separarDespuesDe, StringComparison.Ordinal);
        return texto[..inicioDeLinea] + (separar ? "\n" : string.Empty) + sangria + "    " + linea + "\n" + texto[inicioDeLinea..];
    }

    public static string CuerpoDe(string texto, string firma, string archivo)
    {
        (int apertura, int cierre) = Cuerpo(texto, firma, archivo, null);
        return texto[(apertura + 1)..cierre];
    }

    public static string ReemplazarCuerpo(string texto, string firma, string cuerpo, string archivo)
    {
        (int apertura, int cierre) = Cuerpo(texto, firma, archivo, null);
        return texto[..(apertura + 1)] + cuerpo + texto[cierre..];
    }

    public static string AgregarUsing(string texto, string espacio)
    {
        string linea = $"using {espacio};";
        List<string> lineas = [.. texto.Split('\n')];
        if (lineas.Any(l => l.Trim() == linea))
            return texto;

        int primera = lineas.FindIndex(l => l.StartsWith("using ", StringComparison.Ordinal) && l.TrimEnd().EndsWith(';'));
        int espacioDeNombres = lineas.FindIndex(l => l.StartsWith("namespace ", StringComparison.Ordinal));
        if (primera < 0 || (espacioDeNombres >= 0 && primera > espacioDeNombres))
            return linea + "\n\n" + texto;

        int ultima = primera;
        while (ultima + 1 < lineas.Count && lineas[ultima + 1].StartsWith("using ", StringComparison.Ordinal))
            ultima++;

        int posicion = ultima + 1;
        for (int i = primera; i <= ultima; i++)
        {
            if (CompararUsings(linea, lineas[i].Trim()) < 0)
            {
                posicion = i;
                break;
            }
        }

        lineas.Insert(posicion, linea);
        return string.Join('\n', lineas);
    }

    public static string BloqueDeUsings(IEnumerable<string> espacios)
    {
        List<string> lineas = [.. espacios.Distinct(StringComparer.Ordinal).Select(e => $"using {e};")];
        lineas.Sort(CompararUsings);
        return string.Join('\n', lineas);
    }

    public static string InsertarAntesDe(string texto, string ancla, string linea, string archivo)
    {
        List<string> lineas = [.. texto.Split('\n')];
        if (lineas.Any(l => l.Trim() == linea.Trim()))
            return texto;

        List<int> coincidencias = [.. Enumerable.Range(0, lineas.Count).Where(i => lineas[i].Contains(ancla, StringComparison.Ordinal))];
        if (coincidencias.Count != 1)
            throw new MoldeException($"en {archivo} esperaba una sola línea con `{ancla}` y hay {coincidencias.Count}; agregá a mano esta línea antes de esa:\n    {linea}");

        string original = lineas[coincidencias[0]];
        string sangria = original[..(original.Length - original.TrimStart().Length)];
        lineas.Insert(coincidencias[0], sangria + linea);
        return string.Join('\n', lineas);
    }

    public static (string Variable, string Prefijo, bool Autenticado, bool Anonimo) GrupoDeRutas(string texto, string archivo)
    {
        string cuerpo = CuerpoDe(texto, MapEndpoints, archivo);
        Match grupo = Grupo().Match(cuerpo);
        if (!grupo.Success)
            throw new MoldeException($"`MapEndpoints` de {archivo} no declara un grupo (`RouteGroupBuilder <grupo> = api.MapGroup(\"/<ruta>\")`); el molde registra la ruta de la slice en ese grupo");

        string variable = grupo.Groups[1].Value;
        string cadena = grupo.Groups[3].Value;
        bool Llama(string metodo) =>
            Regex.IsMatch(cadena, $@"\.\s*{metodo}\s*\(")
            || Regex.IsMatch(cuerpo, $@"(?<![\w@.]){Regex.Escape(variable)}\s*\.[^;]*?\.?\s*\b{metodo}\s*\(");
        return (variable, grupo.Groups[2].Value, Llama("RequireAuthorization"), Llama("AllowAnonymous"));
    }

    public static string? Constante(string texto, string nombre)
    {
        Match constante = Regex.Match(texto, $@"\bconst\s+string\s+{Regex.Escape(nombre)}\s*=\s*""([^""]*)""");
        return constante.Success ? constante.Groups[1].Value : null;
    }

    private static int CompararUsings(string a, string b)
    {
        bool sistemaA = a.StartsWith("using System;", StringComparison.Ordinal) || a.StartsWith("using System.", StringComparison.Ordinal);
        bool sistemaB = b.StartsWith("using System;", StringComparison.Ordinal) || b.StartsWith("using System.", StringComparison.Ordinal);
        if (sistemaA != sistemaB)
            return sistemaA ? -1 : 1;

        return string.CompareOrdinal(a.TrimEnd(';'), b.TrimEnd(';'));
    }

    private static string AMano(string? lineaParaPegar) =>
        lineaParaPegar is null ? string.Empty : $"; agregá a mano esta línea al final de ese método:\n    {lineaParaPegar}";

    private static (int Apertura, int Cierre) Cuerpo(string texto, string firma, string archivo, string? lineaParaPegar)
    {
        if (!firma.EndsWith(')'))
            firma = firma + Parametro(texto, firma, archivo, lineaParaPegar) + ")";

        string aMano = AMano(lineaParaPegar);
        int inicio = texto.IndexOf(firma, StringComparison.Ordinal);
        if (inicio < 0 || texto.IndexOf(firma, inicio + firma.Length, StringComparison.Ordinal) >= 0)
            throw new MoldeException($"en {archivo} esperaba un solo `{firma}`{aMano}");

        int apertura = inicio + firma.Length;
        while (apertura < texto.Length && char.IsWhiteSpace(texto[apertura]))
            apertura++;

        if (apertura >= texto.Length || texto[apertura] != '{')
            throw new MoldeException($"en {archivo}, `{firma}` no tiene un cuerpo entre llaves{aMano}");

        return (apertura, FinDeBloque(texto, apertura, archivo));
    }

    private static int FinDeBloque(string t, int apertura, string archivo)
    {
        int profundidad = 0;
        for (int i = apertura; i < t.Length; i++)
        {
            char c = t[i];
            char siguiente = i + 1 < t.Length ? t[i + 1] : '\0';
            if (c == '/' && siguiente == '/')
            {
                i = t.IndexOf('\n', i);
                if (i < 0)
                    break;
            }
            else if (c == '/' && siguiente == '*')
            {
                i = t.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (i < 0)
                    break;
                i++;
            }
            else if (c == '"')
            {
                i = FinDeCadena(t, i);
            }
            else if (c == '\'')
            {
                i = FinDeCaracter(t, i);
            }
            else if (c == '{')
            {
                profundidad++;
            }
            else if (c == '}' && --profundidad == 0)
            {
                return i;
            }
        }

        throw new MoldeException($"en {archivo} no encuentro la llave que cierra el bloque que abre en la posición {apertura}");
    }

    private static int FinDeCadena(string t, int i)
    {
        int comillas = 0;
        while (i + comillas < t.Length && t[i + comillas] == '"')
            comillas++;

        if (comillas >= 3)
        {
            string cierre = new('"', comillas);
            int fin = t.IndexOf(cierre, i + comillas, StringComparison.Ordinal);
            return fin < 0 ? t.Length : fin + comillas - 1;
        }

        bool literal = i > 0 && (t[i - 1] == '@' || (i > 1 && t[i - 1] == '$' && t[i - 2] == '@'));
        for (int j = i + 1; j < t.Length; j++)
        {
            if (literal)
            {
                if (t[j] == '"' && j + 1 < t.Length && t[j + 1] == '"')
                    j++;
                else if (t[j] == '"')
                    return j;
            }
            else if (t[j] == '\\')
            {
                j++;
            }
            else if (t[j] == '"' || t[j] == '\n')
            {
                return j;
            }
        }

        return t.Length;
    }

    private static int FinDeCaracter(string t, int i)
    {
        for (int j = i + 1; j < t.Length; j++)
        {
            if (t[j] == '\\')
                j++;
            else if (t[j] == '\'' || t[j] == '\n')
                return j;
        }

        return t.Length;
    }

    [GeneratedRegex(@"RouteGroupBuilder\s+(@?\w+)\s*=\s*\w+\.MapGroup\(\s*""([^""]*)""\s*\)([^;]*);")]
    private static partial Regex Grupo();
}
