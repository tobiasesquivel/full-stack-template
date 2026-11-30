namespace Molde;

public sealed class Valores : Dictionary<string, string>
{
    public Valores(Proyecto proyecto) : base(StringComparer.Ordinal)
    {
        this["Raiz"] = proyecto.Nombre;
    }

    public Valores Con(string clave, string valor)
    {
        this[clave] = valor;
        return this;
    }
}
