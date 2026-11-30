namespace Molde;

public sealed record Resultado(Plan Plan, IReadOnlyList<Migracion> Migraciones, IReadOnlyList<string> Avisos);
