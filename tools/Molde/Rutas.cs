using System.Text;

namespace Molde;

public static class Rutas
{
    public static bool Chocan(string una, string otra) =>
        Variantes(Segmentos(una)).Any(a => Variantes(Segmentos(otra)).Any(b => Coinciden(a, b)));

    private static bool Coinciden(IReadOnlyList<Segmento> a, IReadOnlyList<Segmento> b)
    {
        int resto = Math.Min(CatchAll(a), CatchAll(b));
        if (resto == int.MaxValue && a.Count != b.Count)
            return false;

        int hasta = Math.Min(resto, Math.Min(a.Count, b.Count));
        for (int i = 0; i < hasta; i++)
        {
            bool iguales = a[i].ConParametro && b[i].ConParametro
                || !a[i].ConParametro && !b[i].ConParametro && a[i].Texto == b[i].Texto;
            if (!iguales)
                return false;
        }

        return true;
    }

    private static int CatchAll(IReadOnlyList<Segmento> segmentos)
    {
        for (int i = 0; i < segmentos.Count; i++)
        {
            if (segmentos[i].CatchAll)
                return i;
        }

        return int.MaxValue;
    }

    private static IEnumerable<IReadOnlyList<Segmento>> Variantes(IReadOnlyList<Segmento> segmentos)
    {
        yield return segmentos;
        if (segmentos.Count > 0 && segmentos[^1].Opcional)
            yield return [.. segmentos.Take(segmentos.Count - 1)];
    }

    private static List<Segmento> Segmentos(string ruta)
    {
        var segmentos = new List<Segmento>();
        var texto = new StringBuilder();
        var parametro = new StringBuilder();
        int parametros = 0;
        bool opcional = false;
        bool catchAll = false;
        string plantilla = ruta.Trim('/');
        for (int i = 0; i < plantilla.Length; i++)
        {
            char c = plantilla[i];
            bool doble = i + 1 < plantilla.Length && plantilla[i + 1] == c;
            if (c == '/')
            {
                Cerrar();
                continue;
            }

            if (c == '{' && !doble)
            {
                parametro.Clear();
                for (i++; i < plantilla.Length; i++)
                {
                    if (plantilla[i] == '}' && !(i + 1 < plantilla.Length && plantilla[i + 1] == '}'))
                        break;
                    if (plantilla[i] == '}')
                        i++;
                    parametro.Append(plantilla[i]);
                }

                string contenido = parametro.ToString();
                parametros++;
                opcional = contenido.EndsWith('?');
                catchAll |= contenido.StartsWith('*');
                texto.Append('\0');
                continue;
            }

            if (c is '{' or '}' && doble)
                i++;

            texto.Append(char.ToLowerInvariant(c));
        }

        if (plantilla.Length > 0)
            Cerrar();

        return segmentos;

        void Cerrar()
        {
            segmentos.Add(new Segmento(texto.ToString(), parametros > 0, parametros == 1 && texto.Length == 1 && opcional, catchAll));
            texto.Clear();
            parametros = 0;
            opcional = false;
            catchAll = false;
        }
    }

    private sealed record Segmento(string Texto, bool ConParametro, bool Opcional, bool CatchAll);
}
