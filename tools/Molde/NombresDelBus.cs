using System.Globalization;
using System.Text.RegularExpressions;

namespace Molde;

public static partial class NombresDelBus
{
    public static string Clase(string emisor) => $"{emisor}Events";

    public static string Exchange(string emisor) => $"{Nombres.Minusculas(emisor)}.events";

    public static string Nombre(string emisor, string evento) => $"{Nombres.Minusculas(emisor)}.{Nombres.Kebab(evento)}";

    public static string Archivo(Proyecto proyecto, string feature, string emisor) =>
        Path.Combine(proyecto.Feature(feature), "MessageNames", $"{Clase(emisor)}.cs");

    public static string ExchangePropio(Plan plan, string feature)
    {
        string archivo = Archivo(plan.Proyecto, feature, feature);
        return plan.Existe(archivo) && ArchivoCSharp.Constante(plan.Leer(archivo), "Exchange") is { } declarado
            ? declarado
            : Exchange(feature);
    }

    public static void ExigirSinConsumidor(Plan plan, string nombre, string? tipo)
    {
        Proyecto proyecto = plan.Proyecto;
        const string motivo = "en un proceso cada mensaje tiene un solo consumidor (AddIntegrationEventHandler y AddSagaMessage rechazan un segundo al arrancar, porque Wolverine acepta un solo handler por mensaje); sumá el efecto nuevo a la slice que ya lo consume";
        string generado = Path.Combine(proyecto.CarpetaDelMonolito, "Internal", "Generated", "WolverineHandlers");
        if (tipo is not null && Directory.Exists(generado))
        {
            string completo = tipo.Split('.')[^1];
            string? handler = Directory.GetFiles(generado, $"{completo}Handler*.cs")
                .FirstOrDefault(h => Regex.IsMatch(File.ReadAllText(h), $@"\b{Regex.Escape(tipo)}\b"));
            if (handler is not null)
                throw new MoldeException($"{tipo} ya tiene consumidor: Wolverine generó {proyecto.Relativa(handler)}; {motivo}");
        }

        string features = Path.Combine(proyecto.Backend, "Features");
        foreach (string carpeta in Directory.Exists(features) ? Directory.GetDirectories(features) : [])
        {
            string feature = Path.GetFileName(carpeta);
            string archivoDeFeature = proyecto.ArchivoDeFeature(feature);
            string mensajes = Path.Combine(carpeta, "MessageNames");
            if (!plan.Existe(archivoDeFeature) || !Directory.Exists(mensajes))
                continue;

            string compacto = Regex.Replace(plan.Leer(archivoDeFeature), @"\s+", string.Empty);
            foreach (string archivo in Directory.GetFiles(mensajes, "*.cs"))
            {
                string clase = Path.GetFileNameWithoutExtension(archivo);
                foreach (Match constante in Regex.Matches(plan.Leer(archivo), $@"const\s+string\s+(\w+)\s*=\s*""{Regex.Escape(nombre)}"""))
                {
                    string uso = $@"\b{Regex.Escape(clase)}\.{constante.Groups[1].Value}\b";
                    if (Registros().Matches(compacto).Any(r => Regex.IsMatch(r.Groups[1].Value, uso)))
                        throw new MoldeException($"{feature} ya consume \"{nombre}\": {motivo}");
                }
            }
        }
    }

    public static int VersionPropia(Plan plan, string feature)
    {
        string archivo = Archivo(plan.Proyecto, feature, feature);
        return plan.Existe(archivo) ? Version(plan.Leer(archivo)) ?? 1 : 1;
    }

    public static (string Exchange, string Nombre, int Version) Leer(Plan plan, string feature, string evento)
    {
        string archivo = Archivo(plan.Proyecto, feature, feature);
        string relativa = plan.Proyecto.Relativa(archivo);
        if (!plan.Existe(archivo))
            throw new MoldeException($"no existe {relativa}; corré primero `evento {evento} --feature {feature}`");

        string texto = plan.Leer(archivo);
        string exchange = ArchivoCSharp.Constante(texto, "Exchange")
            ?? throw new MoldeException($"{relativa} no tiene la constante Exchange");
        string nombre = ArchivoCSharp.Constante(texto, evento)
            ?? throw new MoldeException($"{relativa} no tiene la constante {evento}; corré primero `evento {evento} --feature {feature}`");
        int version = Version(texto)
            ?? throw new MoldeException($"{relativa} no tiene la constante Version");
        return (exchange, nombre, version);
    }

    public static void Declarar(Plan plan, string feature, string emisor, string exchange, string evento, string nombre, int version)
    {
        string archivo = Archivo(plan.Proyecto, feature, emisor);
        string relativa = plan.Proyecto.Relativa(archivo);
        if (!plan.Existe(archivo))
        {
            var valores = new Valores(plan.Proyecto)
                .Con("Feature", feature)
                .Con("Clase", Clase(emisor))
                .Con("Exchange", exchange)
                .Con("Evento", evento)
                .Con("NombreDelEvento", nombre)
                .Con("Version", version.ToString(CultureInfo.InvariantCulture));
            plan.Crear(archivo, Plantillas.Llenar("evento/Nombres.cs", valores));
            return;
        }

        plan.Editar(archivo, texto =>
        {
            string? actual = ArchivoCSharp.Constante(texto, "Exchange");
            if (actual != exchange)
                throw new MoldeException($"{relativa} declara el exchange '{actual}' y esta pieza usa '{exchange}'");

            int? declarada = Version(texto);
            if (declarada != version)
                throw new MoldeException($"{relativa} declara la versión {declarada} y el emisor publica la {version}: el consumidor rechazaría los mensajes; igualá las dos antes de seguir");

            string? existente = ArchivoCSharp.Constante(texto, evento);
            if (existente == nombre)
                return texto;

            if (existente is not null)
                throw new MoldeException($"{relativa} ya declara {evento} = \"{existente}\"");

            return ArchivoCSharp.InsertarAntesDe(texto, "public const int Version", $"public const string {evento} = \"{nombre}\";", relativa);
        });
    }

    private static int? Version(string texto)
    {
        Match version = Regex.Match(texto, @"const\s+int\s+Version\s*=\s*(\d+)\s*;");
        return version.Success ? int.Parse(version.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    [GeneratedRegex(@"(?:AddIntegrationEventHandler|AddSagaMessage)<[^;]*?>\(([^;]*)\);")]
    private static partial Regex Registros();
}
