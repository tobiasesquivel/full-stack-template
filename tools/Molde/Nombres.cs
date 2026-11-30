using System.Text.Json;

namespace Molde;

public static class Nombres
{
    public static readonly IReadOnlySet<string> PalabrasReservadas = new HashSet<string>(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else", "enum",
        "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto",
        "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace",
        "new", "null", "object", "operator", "out", "override", "params", "private", "protected", "public",
        "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string",
        "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked",
        "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    };

    public static void ValidarNombreDeProyecto(string nombre)
    {
        const string regla = "un nombre de proyecto usa solo letras ASCII, dígitos y puntos; cada parte entre puntos empieza con letra y no es una palabra reservada de C#";
        if (string.IsNullOrEmpty(nombre))
            throw new MoldeException($"el nombre del proyecto está vacío: {regla}");

        foreach (string parte in nombre.Split('.'))
        {
            if (parte.Length == 0)
                throw new MoldeException($"'{nombre}' tiene una parte vacía entre puntos: {regla}");

            if (!char.IsAsciiLetter(parte[0]))
                throw new MoldeException($"'{nombre}': la parte '{parte}' no empieza con letra: {regla}");

            foreach (char c in parte)
            {
                if (!char.IsAsciiLetterOrDigit(c))
                    throw new MoldeException($"'{nombre}' tiene el carácter '{c}': {regla}");
            }

            if (PalabrasReservadas.Contains(parte))
                throw new MoldeException($"'{nombre}': '{parte}' es una palabra reservada de C# y no compila como namespace: {regla}");
        }
    }

    public static void ValidarPascal(string nombre, string qué)
    {
        if (nombre.Length == 0 || !char.IsAsciiLetterUpper(nombre[0]) || !nombre.All(char.IsAsciiLetterOrDigit))
            throw new MoldeException($"{qué} '{nombre}' tiene que estar en PascalCase: letras ASCII y dígitos, y empezar con mayúscula");
    }

    public static string? TipoImplicito(string nombre)
    {
        string[] espacios = ["System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks"];
        System.Reflection.Assembly[] ensamblados =
            [typeof(object).Assembly, typeof(Enumerable).Assembly, typeof(List<>).Assembly, typeof(File).Assembly, typeof(HttpClient).Assembly, typeof(Timer).Assembly];
        foreach (string espacio in espacios)
        {
            foreach (System.Reflection.Assembly ensamblado in ensamblados)
            {
                if (ensamblado.GetType($"{espacio}.{nombre}") is { IsPublic: true } tipo)
                    return tipo.FullName;
            }
        }

        return null;
    }

    public static string Kebab(string nombre) => JsonNamingPolicy.KebabCaseLower.ConvertName(nombre);

    public static string Camel(string nombre) => JsonNamingPolicy.CamelCase.ConvertName(nombre);

    public static string Minusculas(string nombre) => nombre.ToLowerInvariant();

    public static string Singular(string plural)
    {
        if (plural.EndsWith("ies", StringComparison.Ordinal) && plural.Length > 3)
            return plural[..^3] + "y";

        if (plural.EndsWith('s') && !plural.EndsWith("ss", StringComparison.Ordinal) && plural.Length > 1)
            return plural[..^1];

        throw new MoldeException($"no sé el singular de '{plural}': pasalo con --entidad");
    }
}
