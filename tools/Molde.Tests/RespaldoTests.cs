using Xunit;

namespace Molde.Tests;

public sealed class RespaldoTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"molde-{Guid.NewGuid():N}");
    private readonly Proyecto _proyecto;

    public RespaldoTests()
    {
        Directory.CreateDirectory(Path.Combine(_raiz, "backend", "Hosts", "Monolith", "bin"));
        Directory.CreateDirectory(Path.Combine(_raiz, "backend", "Features", "Invoices"));
        File.WriteAllText(Path.Combine(_raiz, "backend", "Hosts", "Monolith", "Acme.Shop.csproj"), "<Project />");
        File.WriteAllText(Path.Combine(_raiz, "backend", "Features", "Invoices", "InvoicesFeature.cs"), "original");
        _proyecto = Proyecto.Encontrar(_raiz);
    }

    [Fact]
    public void Restaurar_BorraLoNuevoYDevuelveLoCambiado_SinTocarLaSalidaDeBuild()
    {
        Respaldo respaldo = Respaldo.Tomar(_proyecto);
        string feature = Path.Combine(_raiz, "backend", "Features", "Invoices", "InvoicesFeature.cs");
        string nueva = Path.Combine(_raiz, "backend", "Features", "Invoices", "CreateInvoice", "CreateInvoiceEndpoint.cs");
        string generado = Path.Combine(_raiz, "backend", "Hosts", "Monolith", "Internal", "Generated", "Handler.cs");
        string salida = Path.Combine(_raiz, "backend", "Hosts", "Monolith", "bin", "Acme.Shop.dll");
        File.WriteAllText(feature, "editado");
        foreach (string archivo in new[] { nueva, generado, salida })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
            File.WriteAllText(archivo, "nuevo");
        }

        respaldo.Restaurar();

        Assert.Equal("original", File.ReadAllText(feature));
        Assert.False(Directory.Exists(Path.GetDirectoryName(nueva)));
        Assert.False(Directory.Exists(Path.Combine(_raiz, "backend", "Hosts", "Monolith", "Internal")));
        Assert.True(File.Exists(salida));
    }

    public void Dispose()
    {
        Directory.Delete(_raiz, recursive: true);
    }
}
