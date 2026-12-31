using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Molde;

public sealed class Fuentes
{
    private static readonly HashSet<string> Salidas = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "node_modules" };

    private readonly List<Regla> _reglas = [];

    private Fuentes()
    {
    }

    public static Fuentes Leer(Proyecto proyecto, string csproj)
    {
        var fuentes = new Fuentes();
        string carpeta = Path.GetDirectoryName(csproj)!;
        XElement raiz = XDocument.Load(csproj).Root!;
        bool Apagada(string propiedad) => raiz.Descendants(propiedad).Any(p => p.Value.Trim().Equals("false", StringComparison.OrdinalIgnoreCase));
        if (!Apagada("EnableDefaultItems") && !Apagada("EnableDefaultCompileItems"))
            fuentes._reglas.Add(Regla.Leer(true, carpeta, "**/*.cs"));

        foreach (XElement item in raiz.Descendants("Compile"))
        {
            foreach (XAttribute atributo in item.Attributes().Where(a => a.Name.LocalName is "Include" or "Remove"))
            {
                foreach (string parte in atributo.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    fuentes._reglas.Add(Regla.Leer(atributo.Name.LocalName == "Include", carpeta, parte.Replace("$(BackendRoot)", proyecto.Backend, StringComparison.Ordinal)));
            }
        }

        return fuentes;
    }

    public static List<string> Archivos(string raiz, params string[] extensiones)
    {
        var archivos = new List<string>();
        var pendientes = new Stack<DirectoryInfo>([new DirectoryInfo(raiz)]);
        while (pendientes.TryPop(out DirectoryInfo? carpeta))
        {
            foreach (FileSystemInfo entrada in carpeta.EnumerateFileSystemInfos())
            {
                if (entrada is DirectoryInfo hija)
                {
                    if (!Salidas.Contains(hija.Name) && !hija.Name.StartsWith('.'))
                        pendientes.Push(hija);
                }
                else if (extensiones.Contains(entrada.Extension, StringComparer.OrdinalIgnoreCase))
                {
                    archivos.Add(entrada.FullName);
                }
            }
        }

        archivos.Sort(StringComparer.Ordinal);
        return archivos;
    }

    public List<string> Elegir(IEnumerable<string> archivos)
    {
        List<string> elegidos = [];
        foreach (string archivo in archivos)
        {
            string normal = archivo.Replace('\\', '/');
            if (_reglas.LastOrDefault(regla => regla.Alcanza(normal)) is { Suma: true } regla)
                elegidos.Add(regla.ComoLaEscribeMSBuild(normal));
        }

        return elegidos;
    }

    private sealed record Regla(bool Suma, string Escrita, string Base, Regex Resto)
    {
        private static readonly StringComparison Comparacion = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        public static Regla Leer(bool suma, string carpeta, string glob)
        {
            string normal = glob.Replace('\\', '/');
            if (normal.EndsWith("/**", StringComparison.Ordinal))
                normal += "/*";

            int comodin = normal.IndexOf('*', StringComparison.Ordinal);
            string fija = normal[..(normal.LastIndexOf('/', comodin < 0 ? normal.Length - 1 : comodin) + 1)];
            string desde = Path.GetFullPath(Path.Combine(carpeta, fija)).Replace('\\', '/').TrimEnd('/') + "/";
            string resto = Regex.Escape(normal[fija.Length..])
                .Replace(@"\*\*/", "(?:.*/)?", StringComparison.Ordinal)
                .Replace(@"\*", "[^/]*", StringComparison.Ordinal);
            return new Regla(suma, fija, desde, new Regex($"^{resto}$", OperatingSystem.IsLinux() ? RegexOptions.None : RegexOptions.IgnoreCase));
        }

        public bool Alcanza(string archivo) =>
            archivo.StartsWith(Base, Comparacion) && Resto.IsMatch(archivo[Base.Length..]);

        public string ComoLaEscribeMSBuild(string archivo) =>
            (Escrita + archivo[Base.Length..]).Replace('/', Path.DirectorySeparatorChar);
    }
}
