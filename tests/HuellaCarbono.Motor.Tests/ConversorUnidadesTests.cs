using HuellaCarbono.Motor;

namespace HuellaCarbono.Motor.Tests;

public class ConversorUnidadesTests
{
    [Fact]
    public void CompatiblesIncluyeLaPropiaYLasConvertibles() =>
        Assert.Equal(["gal", "l", "m3"], ConversorUnidades.UnidadesCompatibles("l"));

    [Fact]
    public void CompatiblesFuncionaEnAmbosSentidos() =>
        Assert.Equal(["kwh", "mwh"], ConversorUnidades.UnidadesCompatibles("MWh"));

    [Fact]
    public void CompatiblesDeUnidadSinConversiones() =>
        Assert.Equal(["usd"], ConversorUnidades.UnidadesCompatibles("USD"));

    [Fact]
    public void CompatiblesDeVariasUnidadesSinRepetir() =>
        Assert.Equal(["gal", "kg", "l", "lb", "m3", "t"], ConversorUnidades.UnidadesCompatibles(["l", "kg", "gal"]));

    // Toda unidad que se ofrece en el formulario debe poder convertirse a la del factor.
    [Theory]
    [InlineData("l")]
    [InlineData("kwh")]
    [InlineData("km")]
    [InlineData("kg")]
    public void CadaCompatibleSePuedeConvertir(string unidadFactor)
    {
        foreach (var u in ConversorUnidades.UnidadesCompatibles(unidadFactor))
            Assert.True(ConversorUnidades.TryConvertir(1m, u, unidadFactor, out _), $"{u} → {unidadFactor}");
    }
}
