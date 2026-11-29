using Xunit;

namespace Molde.Tests;

public sealed class NombresTests
{
    [Theory]
    [InlineData("Acme.Shop")]
    [InlineData("Shop")]
    [InlineData("Acme.Shop2.Api")]
    [InlineData("Acme.Event")]
    public void ValidarNombreDeProyecto_AceptaLetrasAsciiDigitosYPuntos(string nombre)
    {
        Nombres.ValidarNombreDeProyecto(nombre);
    }

    [Theory]
    [InlineData("東京", "no empieza con letra")]
    [InlineData("Acme.Identité", "carácter")]
    [InlineData("My-App", "carácter")]
    [InlineData("1Acme", "no empieza con letra")]
    [InlineData("Acme.2Shop", "no empieza con letra")]
    [InlineData("Acme..Shop", "parte vacía")]
    [InlineData("Acme.", "parte vacía")]
    [InlineData("Acme.event", "palabra reservada")]
    [InlineData("class", "palabra reservada")]
    [InlineData("", "vacío")]
    public void ValidarNombreDeProyecto_RechazaConElMotivo(string nombre, string motivo)
    {
        MoldeException error = Assert.Throws<MoldeException>(() => Nombres.ValidarNombreDeProyecto(nombre));

        Assert.Contains(motivo, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PalabrasReservadas_SonLas77DeCSharp()
    {
        Assert.Equal(77, Nombres.PalabrasReservadas.Count);
    }

    [Theory]
    [InlineData("CreateInvoice", "create-invoice")]
    [InlineData("Invoices", "invoices")]
    [InlineData("ApplyPaymentReceived", "apply-payment-received")]
    public void Kebab_DerivaLaFormaDeLaRuta(string nombre, string esperado)
    {
        Assert.Equal(esperado, Nombres.Kebab(nombre));
    }

    [Theory]
    [InlineData("Invoices", "Invoice")]
    [InlineData("Categories", "Category")]
    public void Singular_SacaLaSFinal(string plural, string esperado)
    {
        Assert.Equal(esperado, Nombres.Singular(plural));
    }

    [Theory]
    [InlineData("Address")]
    [InlineData("Staff")]
    public void Singular_PideLaEntidadSiNoSabe(string plural)
    {
        MoldeException error = Assert.Throws<MoldeException>(() => Nombres.Singular(plural));

        Assert.Contains("--entidad", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("invoices")]
    [InlineData("Invoice-Lines")]
    [InlineData("Facturación")]
    [InlineData("")]
    public void ValidarPascal_RechazaLoQueNoEsPascalAscii(string nombre)
    {
        Assert.Throws<MoldeException>(() => Nombres.ValidarPascal(nombre, "La feature"));
    }
}
