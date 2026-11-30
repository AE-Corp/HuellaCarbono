using HuellaCarbono.Motor;

namespace HuellaCarbono.Motor.Tests;

// Las unidades que ofrece el formulario deben seguir las mismas reglas que SeleccionarFactor:
// si se ofrece una unidad, el cálculo encuentra un factor para ella.
public class UnidadesAplicablesTests
{
    private static readonly DateOnly Fecha = new(2025, 3, 1);
    private static readonly Factor DieselChile = new(1, 1, "l", 2.68m, new DateOnly(2025, 1, 1), Region: "CL");
    private static readonly Factor Gasto = new(3, 3, "usd", 0.35m, new DateOnly(2025, 1, 1));

    [Fact]
    public void FactorDeLaRegionDaSusUnidadesCompatibles()
    {
        var r = MotorCalculo.UnidadesAplicables([DieselChile, Gasto], 1, Fecha, "CL");

        Assert.Equal(["gal", "l", "m3"], r.Unidades);
        Assert.Null(r.Motivo);
    }

    [Fact]
    public void FactorDeOtraRegionNoAplica()
    {
        var r = MotorCalculo.UnidadesAplicables([DieselChile, Gasto], 1, Fecha, "AR");

        Assert.Empty(r.Unidades);
        Assert.Equal(MotivoSinFactor.Region, r.Motivo);
    }

    [Fact]
    public void FactorGenericoAplicaATodaRegion() =>
        Assert.Equal(["usd"], MotorCalculo.UnidadesAplicables([Gasto], 3, Fecha, "AR").Unidades);

    [Fact]
    public void FactorNoVigenteALaFechaNoAplica()
    {
        var r = MotorCalculo.UnidadesAplicables([DieselChile], 1, new DateOnly(2024, 12, 31), "CL");

        Assert.Empty(r.Unidades);
        Assert.Equal(MotivoSinFactor.Fecha, r.Motivo);
    }

    [Fact]
    public void CategoriaSinFactores()
    {
        var r = MotorCalculo.UnidadesAplicables([DieselChile], 2, Fecha, "CL");

        Assert.Empty(r.Unidades);
        Assert.Equal(MotivoSinFactor.Categoria, r.Motivo);
    }

    [Theory]
    [InlineData("CL")]
    [InlineData("AR")]
    public void CadaUnidadOfrecidaEncuentraFactorAlCalcular(string region)
    {
        Factor[] factores = [DieselChile, Gasto, new(4, 1, "kg", 3.1m, new DateOnly(2025, 1, 1))];
        foreach (var u in MotorCalculo.UnidadesAplicables(factores, 1, Fecha, region).Unidades)
        {
            var registro = new Registro(1, 1, "1", 10m, u, Fecha);
            Assert.NotNull(MotorCalculo.SeleccionarFactor(factores, registro, region));
        }
    }
}
