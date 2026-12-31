namespace Molde;

public sealed record Ensamblado(string Proyecto, string Compilado, string Salida, string Referencia, string Espacio, string Dependencias, string Arranque, string Opciones)
{
    public string Carpeta => Path.GetDirectoryName(Proyecto)!;

    public string Nombre => Path.GetFileNameWithoutExtension(Proyecto);
}
