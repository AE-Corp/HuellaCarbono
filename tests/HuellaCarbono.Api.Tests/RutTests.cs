using HuellaCarbono.Api.Facturas;

namespace HuellaCarbono.Api.Tests;

public class RutTests
{
    [Theory]
    [InlineData("76111111-6", "76111111-6")]
    [InlineData("77.222.222-k", "77222222-K")]      // con puntos y k minúscula
    [InlineData(" 10000013-K ", "10000013-K")]
    [InlineData("10000004-0", "10000004-0")]        // dígito 0
    [InlineData("60803000-K", "60803000-K")]        // RUT del SII
    [InlineData("1-9", "1-9")]
    public void NormalizaRutValidos(string texto, string esperado) => Assert.Equal(esperado, Rut.Normalizar(texto));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("76111111-5")]      // dígito incorrecto
    [InlineData("761111116")]       // sin guion
    [InlineData("7611A111-6")]
    [InlineData("0-0")]
    [InlineData("1234567890-1")]    // demasiado largo
    [InlineData("-6")]
    public void RechazaRutInvalidos(string? texto) => Assert.Null(Rut.Normalizar(texto));
}
