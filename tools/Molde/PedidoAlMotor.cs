namespace Molde;

public sealed record PedidoAlMotor(string Ensamblado, string Biblioteca, string Espacio, string Carpeta, IReadOnlyList<PedidoDeMigracion> Migraciones, string Generado, string Respuesta);
