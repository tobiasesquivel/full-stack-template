namespace Molde;

public static class Registro
{
    public static void EnServicios(Plan plan, string feature, string linea, params string[] usings) =>
        Insertar(plan, plan.Proyecto.ArchivoDeFeature(feature), ArchivoCSharp.AddServices, linea, usings, null);

    public static void EnRutas(Plan plan, string feature, string linea) =>
        Insertar(plan, plan.Proyecto.ArchivoDeFeature(feature), ArchivoCSharp.MapEndpoints, linea, [], ".MapGroup(");

    public static void EnModelo(Plan plan, string feature, string linea, params string[] usings) =>
        Insertar(plan, plan.Proyecto.ArchivoDeContexto(feature), ArchivoCSharp.OnModelCreating, linea, usings, null);

    private static void Insertar(Plan plan, string archivo, string firma, string linea, string[] usings, string? separarDespuesDe)
    {
        string relativa = plan.Proyecto.Relativa(archivo);
        plan.Editar(archivo, texto =>
        {
            string nuevo = ArchivoCSharp.InsertarAlFinalDelMetodo(texto, firma, linea, relativa, separarDespuesDe);
            if (nuevo == texto)
                return texto;

            foreach (string espacio in usings)
                nuevo = ArchivoCSharp.AgregarUsing(nuevo, espacio);

            return nuevo;
        });
    }
}
