using HuellaCarbono.Motor;

namespace HuellaCarbono.Motor.Tests;

public class MotorCalculoTests
{
    private static readonly Factor Diesel = new(1, 10, "l", 2.68m, new DateOnly(2024, 1, 1));
    private static readonly Registro Reg = new(1, 10, "1", 1000m, "l", new DateOnly(2025, 3, 1));

    [Fact]
    public void CalculoBasico() =>
        Assert.Equal(2680m, MotorCalculo.Calcular(Reg, Diesel).KgCo2e);

    [Fact]
    public void ConversionGalones()
    {
        var r = Reg with { Id = 2, Cantidad = 100m, Unidad = "gal" };
        var res = MotorCalculo.Calcular(r, Diesel);
        Assert.Equal(378.541m, res.CantidadNormalizada);
        Assert.Equal(1014.4899m, res.KgCo2e);
    }

    [Fact]
    public void ConversionInversa() =>
        Assert.Equal(1m, ConversorUnidades.Convertir(1000m, "kwh", "mwh"));

    [Fact]
    public void GasesConGwp()
    {
        var f = Diesel with { Id = 2, KgCo2e = 0, KgCo2 = 2.5m, KgCh4 = 0.001m, KgN2o = 0.0001m };
        // 2.5 + 0.001*28 + 0.0001*265 = 2.5545 por litro
        Assert.Equal(2554.5m, MotorCalculo.Calcular(Reg, f).KgCo2e);
    }

    [Fact]
    public void Alcance2ExigeMetodo()
    {
        var r = new Registro(3, 20, "2", 500m, "kwh", new DateOnly(2025, 1, 1));
        var f = new Factor(3, 20, "kwh", 0.4m, new DateOnly(2024, 1, 1));
        Assert.Throws<ErrorCalculoException>(() => MotorCalculo.Calcular(r, f));
        var res = MotorCalculo.Calcular(r, f, MetodoAlcance2.Ubicacion);
        Assert.Equal(200m, res.KgCo2e);
        Assert.Equal(MetodoAlcance2.Ubicacion, res.MetodoAlcance2);
    }

    [Fact]
    public void Alcance3PorGasto()
    {
        var r = new Registro(4, 30, "3", 1000m, "usd", new DateOnly(2025, 1, 1));
        var f = new Factor(4, 30, "usd", 0.35m, new DateOnly(2024, 1, 1));
        Assert.Equal(350m, MotorCalculo.Calcular(r, f).KgCo2e);
    }

    [Fact]
    public void UnidadIncompatible()
    {
        var r = Reg with { Id = 5, Cantidad = 10m, Unidad = "km" };
        Assert.Throws<ErrorUnidadException>(() => MotorCalculo.Calcular(r, Diesel));
    }

    [Fact]
    public void SeleccionPrefiereRegionYReciente()
    {
        var generico = new Factor(10, 10, "l", 2.7m, new DateOnly(2024, 1, 1));
        var regionalViejo = new Factor(11, 10, "l", 2.6m, new DateOnly(2023, 1, 1), Region: "CL");
        var regionalNuevo = new Factor(12, 10, "l", 2.5m, new DateOnly(2025, 1, 1), Region: "CL");
        var otraRegion = new Factor(13, 10, "l", 2.0m, new DateOnly(2025, 1, 1), Region: "PE");
        var elegido = MotorCalculo.SeleccionarFactor([generico, regionalViejo, regionalNuevo, otraRegion], Reg, "CL");
        Assert.Equal(12, elegido!.Id);
    }

    [Fact]
    public void SeleccionRespetaVigencia()
    {
        var vencido = new Factor(20, 10, "l", 2.7m, new DateOnly(2020, 1, 1), new DateOnly(2024, 12, 31));
        Assert.Null(MotorCalculo.SeleccionarFactor([vencido], Reg));
    }
}
