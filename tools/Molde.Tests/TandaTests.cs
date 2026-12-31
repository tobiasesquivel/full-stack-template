using Xunit;

namespace Molde.Tests;

public sealed class TandaTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"molde-{Guid.NewGuid():N}");

    public TandaTests()
    {
        Directory.CreateDirectory(Path.Combine(_raiz, "backend", "Hosts", "Monolith"));
        File.WriteAllText(Path.Combine(_raiz, "backend", "Hosts", "Monolith", "Acme.Shop.csproj"), "<Project />");
    }

    [Theory]
    [InlineData("+", "feature", "Invoices")]
    [InlineData("feature", "Invoices", "+")]
    [InlineData("feature", "Invoices", "+", "+", "evento", "InvoicePaid", "--feature", "Invoices")]
    public void Tanda_ConUnMasSinPieza_FallaSinEscribir(params string[] args)
    {
        (int codigo, string errores) = Ejecutar(args);

        Assert.Equal(1, codigo);
        Assert.Contains("`+` sin pieza", errores, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_raiz, "backend", "Features")));
    }

    [Fact]
    public void Tanda_SiFallaUnaPiezaDespues_DeshaceLasAnteriores()
    {
        (int codigo, string errores) = Ejecutar("feature", "Invoices", "+", "comando", "PayInvoice", "--feature", "Missing");

        Assert.Equal(1, codigo);
        Assert.Contains("el molde deshizo lo que escribió", errores, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_raiz, "backend", "Features", "Invoices", "InvoicesFeature.cs")));
    }

    [Fact]
    public void Inicializar_EnUnaTanda_Falla()
    {
        (int codigo, string errores) = Ejecutar("inicializar", "+", "feature", "Invoices");

        Assert.Equal(1, codigo);
        Assert.Contains("inicializar va solo", errores, StringComparison.Ordinal);
    }

    [Fact]
    public void Ejecutar_ConOtroMoldeCorriendoEnElProyecto_FallaSinEscribir()
    {
        string obj = Directory.CreateDirectory(Path.Combine(_raiz, "backend", "obj")).FullName;
        using (new FileStream(Path.Combine(obj, "molde.turno"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            (int codigo, string errores) = Ejecutar("feature", "Invoices");

            Assert.Equal(1, codigo);
            Assert.Contains("ya hay otro molde corriendo", errores, StringComparison.Ordinal);
        }

        Assert.False(Directory.Exists(Path.Combine(_raiz, "backend", "Features")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_raiz))
            Directory.Delete(_raiz, recursive: true);
    }

    private (int Codigo, string Errores) Ejecutar(params string[] args)
    {
        using var salida = new StringWriter();
        using var errores = new StringWriter();
        int codigo = Cli.Ejecutar(args, Path.Combine(_raiz, "backend"), salida, errores);
        return (codigo, errores.ToString());
    }
}
