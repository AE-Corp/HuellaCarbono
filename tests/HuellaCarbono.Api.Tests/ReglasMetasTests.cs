namespace HuellaCarbono.Api.Tests;

public class ReglasMetasTests
{
    [Theory]
    [InlineData(null, 2030, 42.0)]
    [InlineData("1", 2026, 0.01)]
    [InlineData("3", 2100, 100.0)]
    public void MetasValidas(string? alcance, int objetivo, double porcentaje) =>
        Assert.Null(ReglasMetas.ErrorMeta(2025, alcance, objetivo, (decimal)porcentaje));

    [Theory]
    [InlineData("4", 2030, 42.0)]       // alcance inexistente
    [InlineData(null, 2025, 42.0)]      // igual al año base
    [InlineData(null, 2020, 42.0)]      // antes del año base
    [InlineData(null, 2101, 42.0)]      // demasiado lejos
    [InlineData(null, 2030, 0.0)]       // sin reducción
    [InlineData(null, 2030, 100.5)]     // más de 100 %
    [InlineData(null, 2030, 42.125)]    // más de 2 decimales
    public void MetasInvalidas(string? alcance, int objetivo, double porcentaje) =>
        Assert.NotNull(ReglasMetas.ErrorMeta(2025, alcance, objetivo, (decimal)porcentaje));

    // Meta: −50 % en 2030 desde 1.000 t en 2025 (5 años): cada año se esperan 100 t menos, y desde 2030, 500 t.
    [Theory]
    [InlineData(2025, 1000)]
    [InlineData(2027, 800)]
    [InlineData(2030, 500)]
    [InlineData(2035, 500)]
    public void TrayectoriaLineal(int anio, int esperado) =>
        Assert.Equal(esperado, ReglasMetas.Esperado(1000m, 2025, 2030, 50m, anio));

    [Fact]
    public void AntesDelAnioBaseLaMetaNoAplica() =>
        Assert.Null(ReglasMetas.Esperado(1000m, 2025, 2030, 50m, 2024));
}
