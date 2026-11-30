using Xunit;

namespace Molde.Tests;

public sealed class RutasTests
{
    [Theory]
    [InlineData("/{id:guid}", "/{x:bool}")]
    [InlineData("/{id:guid}", "/{prefix}-{suffix}")]
    [InlineData("/{id:guid}", "/{legacyId:guid:regex(^[a-fA-F0-9-]{{36}}$)}")]
    [InlineData("/{id:guid}", "/{id:guid:minlength(36)}")]
    [InlineData("/{id:guid}/archive", "/{x}/Archive")]
    [InlineData("/{id?}", "")]
    [InlineData("/{*resto}", "/{id:guid}/archive")]
    [InlineData("/{**resto}", "")]
    [InlineData("/Paid", "/paid/")]
    [InlineData("/a/{x:regex(^b/c$)}", "/a/{id}")]
    public void Chocan_CuandoElRouterPuedeEncontrarLasDos(string una, string otra)
    {
        Assert.True(Rutas.Chocan(una, otra));
        Assert.True(Rutas.Chocan(otra, una));
    }

    [Theory]
    [InlineData("/{id:guid}", "/paid")]
    [InlineData("/{id:guid}", "")]
    [InlineData("/{id:guid}/archive", "/{id:guid}/restore")]
    [InlineData("/a/{id}", "/b/{id}")]
    [InlineData("/{id:guid}", "/{id:guid}/archive")]
    [InlineData("/{{literal}}", "/{id}")]
    public void NoChocan_CuandoUnSegmentoLiteralLasSepara(string una, string otra)
    {
        Assert.False(Rutas.Chocan(una, otra));
        Assert.False(Rutas.Chocan(otra, una));
    }
}
