using Xunit;

namespace Molde.Tests;

public sealed class AnalizadoresTests
{
    private static readonly string[] Opciones = ["/analyzer:C:\\sdk\\codestyle\\cs\\Estilo.dll", "/analyzer:/nuget/dune/Dune.dll", "/nullable:enable"];

    [Fact]
    public void SoloLosQueDanError_ApagaElRestoYSacaElAnalizadorDeEstilo()
    {
        (string config, IReadOnlyList<string> opciones) = Analizadores.SoloLosQueDanError(
            Sarif("""{ "descriptor": { "id": "DUNE0001" }, "configuration": { "level": "error" } }"""), new HashSet<string> { "CA0002" }, Opciones);

        Assert.Contains("dotnet_diagnostic.DUNE0001.severity = error\n", config, StringComparison.Ordinal);
        Assert.Contains("dotnet_diagnostic.CA0001.severity = none\n", config, StringComparison.Ordinal);
        Assert.Contains("dotnet_diagnostic.CA0002.severity = warning\n", config, StringComparison.Ordinal);
        Assert.Contains("dotnet_diagnostic.CA0003.severity = none\n", config, StringComparison.Ordinal);
        Assert.Contains("dotnet_diagnostic.IDE0001.severity = none\n", config, StringComparison.Ordinal);
        Assert.Equal(Opciones[1..], opciones);
    }

    [Fact]
    public void SoloLosQueDanError_ConUnaReglaDeEstiloQueDaError_DejaSuAnalizador()
    {
        (string config, IReadOnlyList<string> opciones) = Analizadores.SoloLosQueDanError(
            Sarif("""{ "descriptor": { "id": "IDE0001" }, "configuration": { "level": "error" } }"""), new HashSet<string>(), Opciones);

        Assert.Contains("dotnet_diagnostic.IDE0001.severity = error\n", config, StringComparison.Ordinal);
        Assert.Equal(Opciones, opciones);
    }

    [Fact]
    public void SoloLosQueDanError_SinReglas_Falla()
    {
        Assert.Throws<MoldeException>(() => Analizadores.SoloLosQueDanError(
            """{ "runs": [{ "tool": { "driver": { "rules": [] } }, "invocations": [{}] }] }""", new HashSet<string>(), Opciones));
    }

    [Theory]
    [InlineData("error DUNE0032: 'backend/Hosts/Tasks' declara Tasks y no compila ningún archivo", true)]
    [InlineData("error DUNE0032: falta Tasks\nerror CS0006: Metadata file 'x.dll' could not be found", false)]
    [InlineData("error AD0001: Analyzer 'X' threw an exception", false)]
    [InlineData("Unhandled exception. System.IO.IOException", false)]
    public void SoloSeQuejanLasReglas_DistingueUnaReglaDeUnaFallaDelCompilador(string salida, bool esperado)
    {
        Assert.Equal(esperado, Analizadores.SoloSeQuejanLasReglas(salida));
    }

    private static string Sarif(string cambio) => $$"""
        { "runs": [{
          "tool": { "driver": { "rules": [
            { "id": "DUNE0001", "defaultConfiguration": { "level": "warning" } },
            { "id": "CA0001" },
            { "id": "CA0002" },
            { "id": "CA0003", "defaultConfiguration": { "enabled": false } },
            { "id": "IDE0001", "defaultConfiguration": { "level": "note" } }
          ] } },
          "invocations": [{ "ruleConfigurationOverrides": [{{cambio}}] }]
        }] }
        """;
}
