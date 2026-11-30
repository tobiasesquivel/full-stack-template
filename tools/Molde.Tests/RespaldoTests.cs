using Xunit;

namespace Molde.Tests;

public sealed class RespaldoTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"molde-{Guid.NewGuid():N}");
    private readonly Proyecto _proyecto;

    public RespaldoTests()
    {
        Directory.CreateDirectory(Path.Combine(_raiz, "backend", "Hosts", "Monolith", "bin"));
        Directory.CreateDirectory(Path.Combine(_raiz, "backend", "Features", "Invoices", "Persistence", "Migrations"));
        Directory.CreateDirectory(Path.Combine(_raiz, "backend", "Features", "Users"));
        File.WriteAllText(Path.Combine(_raiz, "backend", "Hosts", "Monolith", "Acme.Shop.csproj"), "<Project />");
        File.WriteAllText(Path.Combine(_raiz, "backend", "Features", "Invoices", "InvoicesFeature.cs"), "original");
        File.WriteAllText(Path.Combine(_raiz, "backend", "Features", "Invoices", "Persistence", "Migrations", "InvoicesDbContextModelSnapshot.cs"), "snapshot");
        File.WriteAllText(Path.Combine(_raiz, "backend", "Features", "Users", "UsersFeature.cs"), "users");
        _proyecto = Proyecto.Encontrar(_raiz);
    }

    [Fact]
    public void Deshacer_DevuelveLoQueEscribioElMolde_YNoTocaLoQueOtroCambioMientrasCorria()
    {
        var plan = new Plan(_proyecto);
        string feature = _proyecto.ArchivoDeFeature("Invoices");
        string nueva = Path.Combine(_proyecto.Feature("Invoices"), "CreateInvoice", "CreateInvoiceEndpoint.cs");
        string otraNueva = Path.Combine(_proyecto.Feature("Invoices"), "CreateInvoice", "CreateInvoiceTests.cs");
        plan.Editar(feature, _ => "editado");
        plan.Crear(nueva, "endpoint");
        plan.Crear(otraNueva, "tests");
        plan.Escribir(TextWriter.Null);
        File.WriteAllText(otraNueva, "otra persona lo cambió");
        string ajeno = Path.Combine(_proyecto.Feature("Users"), "Nuevo.cs");
        File.WriteAllText(ajeno, "de otra persona");

        IReadOnlyList<string> tocados = plan.Deshacer();

        Assert.Equal("original", File.ReadAllText(feature));
        Assert.False(File.Exists(nueva));
        Assert.Equal("otra persona lo cambió", File.ReadAllText(otraNueva));
        Assert.Equal([otraNueva], tocados);
        Assert.Equal("de otra persona", File.ReadAllText(ajeno));
    }

    [Fact]
    public void Restaurar_DevuelveSoloLaSalidaDeLasHerramientas()
    {
        Respaldo respaldo = Respaldo.DeLaSalidaDeHerramientas(_proyecto, ["Invoices"]);
        string snapshot = Path.Combine(_proyecto.Feature("Invoices"), "Persistence", "Migrations", "InvoicesDbContextModelSnapshot.cs");
        string migracion = Path.Combine(_proyecto.Feature("Invoices"), "Persistence", "Migrations", "20261130000000_AddInvoicePaid.cs");
        string generado = Path.Combine(_proyecto.CarpetaDelMonolito, "Internal", "Generated", "WolverineHandlers", "InvoicePaidHandler1.cs");
        string suelto = Path.Combine(_proyecto.CarpetaDelMonolito, "Migrations", "InvoicesDbContextModelSnapshot.cs");
        string salida = Path.Combine(_proyecto.CarpetaDelMonolito, "bin", "Acme.Shop.dll");
        string users = _proyecto.ArchivoDeFeature("Users");
        File.WriteAllText(snapshot, "snapshot nuevo");
        foreach (string archivo in new[] { migracion, generado, suelto, salida })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
            File.WriteAllText(archivo, "nuevo");
        }

        File.WriteAllText(users, "otra persona lo cambió");

        respaldo.Restaurar();

        Assert.Equal("snapshot", File.ReadAllText(snapshot));
        Assert.False(File.Exists(migracion));
        Assert.False(File.Exists(generado));
        Assert.False(File.Exists(suelto));
        Assert.True(File.Exists(salida));
        Assert.Equal("otra persona lo cambió", File.ReadAllText(users));
    }

    public void Dispose()
    {
        Directory.Delete(_raiz, recursive: true);
    }
}
