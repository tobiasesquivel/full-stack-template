using Xunit;

namespace Molde.Tests;

public sealed class RespaldoTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"molde-{Guid.NewGuid():N}");
    private readonly Proyecto _proyecto;
    private readonly string _migraciones;

    public RespaldoTests()
    {
        Directory.CreateDirectory(Path.Combine(_raiz, "backend", "Hosts", "Monolith", "bin"));
        Directory.CreateDirectory(Path.Combine(_raiz, "backend", "Features", "Users"));
        File.WriteAllText(Path.Combine(_raiz, "backend", "Hosts", "Monolith", "Acme.Shop.csproj"), "<Project />");
        _proyecto = Proyecto.Encontrar(_raiz);
        _migraciones = Path.Combine(_proyecto.Feature("Invoices"), "Persistence", "Migrations");
        Directory.CreateDirectory(_migraciones);
        File.WriteAllText(_proyecto.ArchivoDeFeature("Invoices"), "original");
        File.WriteAllText(Path.Combine(_migraciones, "InvoicesDbContextModelSnapshot.cs"), "snapshot");
        File.WriteAllText(Path.Combine(_migraciones, "20261129000000_InitialCreate.cs"), "inicial");
        File.WriteAllText(_proyecto.ArchivoDeFeature("Users"), "users");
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
    public void Restaurar_SinPasosCorridos_NoTocaMigracionesNiCodigoGenerado()
    {
        var respaldo = new Respaldo(_proyecto);
        string inicial = Path.Combine(_migraciones, "20261129000000_InitialCreate.cs");
        string ajena = Path.Combine(_migraciones, "20261130000000_AddByHand.cs");
        string generado = Path.Combine(_proyecto.CarpetaDelMonolito, "Internal", "Generated", "WolverineHandlers", "Handler1.cs");
        File.WriteAllText(inicial, "editada por otra persona");
        File.WriteAllText(ajena, "de otra persona");
        Directory.CreateDirectory(Path.GetDirectoryName(generado)!);
        File.WriteAllText(generado, "otra persona corrió codegen");

        respaldo.Restaurar();

        Assert.Equal("editada por otra persona", File.ReadAllText(inicial));
        Assert.Equal("de otra persona", File.ReadAllText(ajena));
        Assert.Equal("otra persona corrió codegen", File.ReadAllText(generado));
    }

    [Fact]
    public void Restaurar_DevuelveSoloLaMigracionDeLaPiezaSuSnapshotYElCodigoGenerado()
    {
        var respaldo = new Respaldo(_proyecto);
        string generado = Path.Combine(_proyecto.CarpetaDelMonolito, "Internal", "Generated", "WolverineHandlers", "Handler1.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(generado)!);
        File.WriteAllText(generado, "antes");
        respaldo.AntesDeMigrar(_migraciones, "AddInvoicePaid", "InvoicesDbContext");
        string migracion = Path.Combine(_migraciones, "20261130000001_AddInvoicePaid.cs");
        string diseño = Path.Combine(_migraciones, "20261130000001_AddInvoicePaid.Designer.cs");
        string ajena = Path.Combine(_migraciones, "20261130000002_AddByHand.cs");
        string suelto = Path.Combine(_proyecto.CarpetaDelMonolito, "Migrations", "InvoicesDbContextModelSnapshot.cs");
        foreach (string archivo in new[] { migracion, diseño, ajena, suelto })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
            File.WriteAllText(archivo, "nuevo");
        }

        respaldo.AntesDeMoverSnapshot(_migraciones, "InvoicesDbContext");
        File.WriteAllText(Path.Combine(_migraciones, "InvoicesDbContextModelSnapshot.cs"), "snapshot nuevo");
        respaldo.AntesDeRegenerarWolverine();
        File.WriteAllText(generado, "después");
        string nuevoGenerado = Path.Combine(Path.GetDirectoryName(generado)!, "Handler2.cs");
        File.WriteAllText(nuevoGenerado, "nuevo");

        respaldo.Restaurar();

        Assert.False(File.Exists(migracion));
        Assert.False(File.Exists(diseño));
        Assert.False(File.Exists(suelto));
        Assert.Equal("nuevo", File.ReadAllText(ajena));
        Assert.Equal("snapshot", File.ReadAllText(Path.Combine(_migraciones, "InvoicesDbContextModelSnapshot.cs")));
        Assert.Equal("antes", File.ReadAllText(generado));
        Assert.False(File.Exists(nuevoGenerado));
    }

    [Fact]
    public void Restaurar_SiEfNoLlegoAMigrar_NoTocaElSnapshotQueOtroEditoMientrasCorria()
    {
        var respaldo = new Respaldo(_proyecto);
        string snapshot = Path.Combine(_migraciones, "InvoicesDbContextModelSnapshot.cs");
        respaldo.AntesDeMigrar(_migraciones, "AddInvoicePaid", "InvoicesDbContext");
        File.WriteAllText(snapshot, "editado por otra persona");

        respaldo.Restaurar();

        Assert.Equal("editado por otra persona", File.ReadAllText(snapshot));
    }

    [Fact]
    public void Restaurar_SiElSnapshotNoEstabaAlMoverlo_BorraElQueDejoElMolde()
    {
        var respaldo = new Respaldo(_proyecto);
        string snapshot = Path.Combine(_migraciones, "InvoicesDbContextModelSnapshot.cs");
        respaldo.AntesDeMigrar(_migraciones, "AddInvoicePaid", "InvoicesDbContext");
        File.Delete(snapshot);
        respaldo.AntesDeMoverSnapshot(_migraciones, "InvoicesDbContext");
        File.WriteAllText(snapshot, "del molde");

        respaldo.Restaurar();

        Assert.False(File.Exists(snapshot));
    }

    [Fact]
    public void Restaurar_SiElSnapshotAparecioYElMoldeNoLoMovio_NoLoBorra()
    {
        var respaldo = new Respaldo(_proyecto);
        string snapshot = Path.Combine(_migraciones, "InvoicesDbContextModelSnapshot.cs");
        File.Delete(snapshot);
        respaldo.AntesDeMigrar(_migraciones, "AddInvoicePaid", "InvoicesDbContext");
        File.WriteAllText(snapshot, "de otra persona");

        respaldo.Restaurar();

        Assert.Equal("de otra persona", File.ReadAllText(snapshot));
    }

    [Fact]
    public void Restaurar_AntesDeQueSeCreeLaCarpetaDeMigraciones_NoInformaArchivosSinDevolver()
    {
        var respaldo = new Respaldo(_proyecto);
        respaldo.AntesDeMigrar(Path.Combine(_proyecto.Feature("Orders"), "Persistence", "Migrations"), "InitialCreate", "OrdersDbContext");

        Assert.Empty(respaldo.Restaurar());
    }

    public void Dispose()
    {
        Directory.Delete(_raiz, recursive: true);
    }
}
