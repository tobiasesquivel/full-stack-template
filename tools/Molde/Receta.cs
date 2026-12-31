namespace Molde;

public sealed record Receta(string Huella, string Paquetes, string Csc, IReadOnlyList<Ensamblado> Bibliotecas, Ensamblado Monolito, Ensamblado? Pruebas);
