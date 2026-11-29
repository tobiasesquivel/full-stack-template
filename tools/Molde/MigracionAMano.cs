using System.Text.RegularExpressions;

namespace Molde;

public sealed partial record MigracionAMano(string Nombre, string CuerpoUp, string CuerpoDown)
{
    public const string Up = "protected override void Up(MigrationBuilder migrationBuilder)";
    public const string Down = "protected override void Down(MigrationBuilder migrationBuilder)";

    public static MigracionAMano? Leer(string archivo, string relativa)
    {
        string texto = File.ReadAllText(archivo).ReplaceLineEndings("\n");
        string up = ArchivoCSharp.CuerpoDe(texto, Up, relativa);
        bool soloSql = Sql().Replace(up, string.Empty).Trim().Length == 0;
        if (!soloSql || !up.Contains("CREATE ", StringComparison.OrdinalIgnoreCase))
            return null;

        string nombre = NombreDeArchivo().Match(Path.GetFileName(archivo)).Groups[1].Value;
        return new MigracionAMano(nombre, up, ArchivoCSharp.CuerpoDe(texto, Down, relativa));
    }

    [GeneratedRegex(@"migrationBuilder\.Sql\(\s*(""""""[\s\S]*?""""""|@?""(?:[^""\\]|\\.|"""")*"")\s*\);")]
    private static partial Regex Sql();

    [GeneratedRegex(@"^\d{14}_(\w+)\.cs$")]
    private static partial Regex NombreDeArchivo();
}
