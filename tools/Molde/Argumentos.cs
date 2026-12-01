namespace Molde;

public sealed class Argumentos
{
    private static readonly HashSet<string> Banderas = new(StringComparer.Ordinal) { "con-dueño", "con-dueno", "alta", "por-id", "edicion", "edición", "listado" };

    private readonly Dictionary<string, string?> _opciones;
    private readonly List<string> _posicionales;

    private Argumentos(string comando, List<string> posicionales, Dictionary<string, string?> opciones)
    {
        Comando = comando;
        _posicionales = posicionales;
        _opciones = opciones;
    }

    public string Comando { get; }

    public static Argumentos Leer(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
            throw new MoldeException("falta el comando");

        var posicionales = new List<string>();
        var opciones = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (int i = 1; i < args.Count; i++)
        {
            string arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                posicionales.Add(arg);
                continue;
            }

            string nombre = arg[2..];
            if (opciones.ContainsKey(nombre))
                throw new MoldeException($"--{nombre} aparece dos veces");

            if (Banderas.Contains(nombre))
            {
                opciones[nombre] = null;
                continue;
            }

            if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                throw new MoldeException($"--{nombre} necesita un valor");

            opciones[nombre] = args[++i];
        }

        return new Argumentos(args[0], posicionales, opciones);
    }

    public string Nombre(string qué)
    {
        if (_posicionales.Count != 1)
            throw new MoldeException($"{Comando} recibe un solo nombre: {qué}");

        return _posicionales[0];
    }

    public void SinNombre()
    {
        if (_posicionales.Count != 0)
            throw new MoldeException($"{Comando} no recibe nombres: sobra '{_posicionales[0]}'");
    }

    public string Requerida(string opcion) =>
        Opcional(opcion) ?? throw new MoldeException($"{Comando} necesita --{opcion}");

    public string? Opcional(string opcion) =>
        _opciones.TryGetValue(opcion, out string? valor) ? valor : null;

    public bool Bandera(params string[] nombres) => nombres.Any(_opciones.ContainsKey);

    public void Admite(params string[] conocidas)
    {
        string? desconocida = _opciones.Keys.FirstOrDefault(o => !conocidas.Contains(o, StringComparer.Ordinal));
        if (desconocida is not null)
            throw new MoldeException($"{Comando} no conoce --{desconocida}; admite {(conocidas.Length == 0 ? "ninguna opción" : string.Join(", ", conocidas.Select(c => "--" + c)))}");
    }
}
