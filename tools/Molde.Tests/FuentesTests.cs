using Xunit;

namespace Molde.Tests;

public sealed class FuentesTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"molde-{Guid.NewGuid():N}");
    private readonly Proyecto _proyecto;

    public FuentesTests()
    {
        Directory.CreateDirectory(Path.Combine(_raiz, "backend", "Hosts", "Monolith"));
        Directory.CreateDirectory(Path.Combine(_raiz, "backend", "Tests"));
        File.WriteAllText(Path.Combine(_raiz, "backend", "Hosts", "Monolith", "Acme.Shop.csproj"), "<Project />");
        _proyecto = Proyecto.Encontrar(_raiz);
    }

    [Fact]
    public void Elegir_AplicaLasReglasEnOrdenYEscribeCadaRutaComoMSBuild()
    {
        string csproj = Csproj("""
            <Project>
              <PropertyGroup>
                <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
              </PropertyGroup>
              <ItemGroup>
                <Compile Include="Program.cs" />
                <Compile Include="$(BackendRoot)/Features/**/*.cs" />
                <Compile Remove="$(BackendRoot)/Features/**/*Tests.cs" />
              </ItemGroup>
            </Project>
            """);
        string slice = Path.Combine(_proyecto.Feature("Users"), "GetUser", "GetUserQuery.cs");
        string[] archivos =
        [
            Path.Combine(_proyecto.CarpetaDelMonolito, "Program.cs"),
            Path.Combine(_proyecto.CarpetaDelMonolito, "Suelto.cs"),
            slice,
            Path.Combine(_proyecto.Feature("Users"), "GetUser", "GetUserTests.cs"),
        ];

        List<string> elegidos = Fuentes.Leer(_proyecto, csproj).Elegir(archivos);

        Assert.Equal(["Program.cs", slice], elegidos);
    }

    [Fact]
    public void Elegir_ConUnaCarpetaEnteraExcluida_SacaTambienSusSubcarpetas()
    {
        string csproj = Csproj("""
            <Project>
              <PropertyGroup>
                <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
              </PropertyGroup>
              <ItemGroup>
                <Compile Include="$(BackendRoot)/Features/**/*.cs" />
                <Compile Remove="$(BackendRoot)/Features/Orders/**" />
              </ItemGroup>
            </Project>
            """);
        string queda = Path.Combine(_proyecto.Feature("Users"), "GetUser", "GetUserQuery.cs");
        string[] archivos =
        [
            queda,
            Path.Combine(_proyecto.Feature("Orders"), "OrdersFeature.cs"),
            Path.Combine(_proyecto.Feature("Orders"), "GetOrder", "GetOrderQuery.cs"),
        ];

        Assert.Equal([queda], Fuentes.Leer(_proyecto, csproj).Elegir(archivos));
    }

    [Fact]
    public void Archivos_DelProyecto_SumaElGatewaySiExiste()
    {
        string gateway = Path.Combine(_raiz, "gateway", "Program.cs");
        Assert.Empty(_proyecto.Archivos(".cs"));

        Directory.CreateDirectory(Path.GetDirectoryName(gateway)!);
        File.WriteAllText(gateway, string.Empty);

        Assert.Equal([gateway], _proyecto.Archivos(".cs"));
    }

    [Fact]
    public void Elegir_ConUnPatronRelativoHaciaArriba_DejaLaRutaRelativa()
    {
        string csproj = Path.Combine(_proyecto.Backend, "Tests", "Acme.Shop.Tests.csproj");
        File.WriteAllText(csproj, """<Project><ItemGroup><Compile Include="../Features/**/*Tests.cs" /></ItemGroup></Project>""");
        string[] archivos =
        [
            Path.Combine(_proyecto.Backend, "Tests", "Support", "Base.cs"),
            Path.Combine(_proyecto.Feature("Users"), "GetUser", "GetUserTests.cs"),
            Path.Combine(_proyecto.Feature("Users"), "GetUser", "GetUserQuery.cs"),
        ];

        List<string> elegidos = Fuentes.Leer(_proyecto, csproj).Elegir(archivos);

        Assert.Equal([Path.Combine("Support", "Base.cs"), Path.Combine("..", "Features", "Users", "GetUser", "GetUserTests.cs")], elegidos);
    }

    [Fact]
    public void Archivos_NoEntraEnLasCarpetasDeSalidaNiEnLasOcultas()
    {
        string visible = Path.Combine(_proyecto.Backend, "Tests", "Visible.cs");
        foreach (string archivo in new[] { visible, Path.Combine(_proyecto.Backend, "Tests", "obj", "A.cs"), Path.Combine(_proyecto.Backend, "bin", "B.cs"), Path.Combine(_proyecto.Backend, ".scratch", "C.cs") })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
            File.WriteAllText(archivo, string.Empty);
        }

        Assert.Equal([visible], Fuentes.Archivos(_proyecto.Backend, ".cs"));
    }

    public void Dispose()
    {
        Directory.Delete(_raiz, recursive: true);
    }

    private string Csproj(string contenido)
    {
        File.WriteAllText(_proyecto.Monolito, contenido);
        return _proyecto.Monolito;
    }
}
