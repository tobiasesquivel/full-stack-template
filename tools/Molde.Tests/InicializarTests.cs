using Xunit;

namespace Molde.Tests;

public sealed class InicializarTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"molde-{Guid.NewGuid():N}");
    private readonly Proyecto _proyecto;

    public InicializarTests()
    {
        Directory.CreateDirectory(Path.Combine(_raiz, "backend", "Hosts", "Monolith"));
        File.WriteAllText(Path.Combine(_raiz, "backend", "Hosts", "Monolith", "Molde.csproj"), "<Project />");
        _proyecto = Proyecto.Encontrar(_raiz);
    }

    [Fact]
    public void ExigirProyectosUnicos_ConDosProyectosDelMismoNombre_PideOtroNombre()
    {
        File.WriteAllText(Path.Combine(_raiz, "Molde.slnx"), """
            <Solution>
              <Project Path="backend/Hosts/Monolith/Molde.csproj" />
              <Project Path="backend/Tests/Molde.Tests.csproj" />
              <Project Path="tools/Molde/Molde.csproj" />
              <Project Path="tools/Molde.Tests/Molde.Tests.csproj" />
            </Solution>
            """);

        MoldeException error = Assert.Throws<MoldeException>(() => Inicializar.ExigirProyectosUnicos(_proyecto, "Molde"));

        Assert.Contains("dos proyectos llamados Molde", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ExigirProyectosUnicos_ConNombresDistintos_NoFalla()
    {
        File.WriteAllText(Path.Combine(_raiz, "Acme.Shop.slnx"), """
            <Solution>
              <Project Path="backend/Hosts/Monolith/Acme.Shop.csproj" />
              <Project Path="backend/Tests/Acme.Shop.Tests.csproj" />
              <Project Path="tools/Molde/Molde.csproj" />
              <Project Path="tools/Molde.Tests/Molde.Tests.csproj" />
            </Solution>
            """);

        Inicializar.ExigirProyectosUnicos(_proyecto, "Acme.Shop");
    }

    public void Dispose()
    {
        Directory.Delete(_raiz, recursive: true);
    }
}
