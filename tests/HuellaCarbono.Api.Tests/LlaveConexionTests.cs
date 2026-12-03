using HuellaCarbono.Api.Seguridad;

namespace HuellaCarbono.Api.Tests;

public class LlaveConexionTests
{
    [Fact]
    public void LlaveTieneFormatoYLargoEsperados()
    {
        var llave = LlaveConexion.Generar();
        Assert.StartsWith("hc_", llave.Texto);
        Assert.Equal(LlaveConexion.Largo, llave.Texto.Length);
        Assert.True(LlaveConexion.FormatoValido(llave.Texto));
        Assert.Equal(llave.Texto[..8], llave.Prefijo);
    }

    [Fact]
    public void DosLlavesNuncaSonIguales()
    {
        var llaves = Enumerable.Range(0, 1000).Select(_ => LlaveConexion.Generar().Texto).ToHashSet();
        Assert.Equal(1000, llaves.Count);
    }

    [Fact]
    public void ElHashEsDeterministaYNoContieneLaLlave()
    {
        var llave = LlaveConexion.Generar();
        Assert.Equal(llave.Hash, LlaveConexion.CalcularHash(llave.Texto));
        Assert.Equal(64, llave.Hash.Length);
        Assert.DoesNotContain(llave.Texto[3..], llave.Hash);
        Assert.NotEqual(llave.Hash, LlaveConexion.CalcularHash(LlaveConexion.Generar().Texto));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hc_corta")]
    [InlineData("xx_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]       // otro inicio
    [InlineData("hc_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]       // carácter fuera de base64url
    [InlineData("hc_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]      // un carácter de más
    public void RechazaLoQueNoEsUnaLlave(string? texto) => Assert.False(LlaveConexion.FormatoValido(texto));
}

public class FrenoLlavesInvalidasTests
{
    private sealed class Reloj(DateTimeOffset ahora) : TimeProvider
    {
        public DateTimeOffset Ahora { get; set; } = ahora;
        public override DateTimeOffset GetUtcNow() => Ahora;
    }

    private static readonly DateTimeOffset InicioDeMinuto = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FrenaAlLlegarAlMaximoEnElMismoMinuto()
    {
        var freno = new FrenoLlavesInvalidas(3, new Reloj(InicioDeMinuto));
        freno.RegistrarFallo("10.0.0.1");
        freno.RegistrarFallo("10.0.0.1");
        Assert.False(freno.Frenada("10.0.0.1"));
        freno.RegistrarFallo("10.0.0.1");
        Assert.True(freno.Frenada("10.0.0.1"));
        Assert.False(freno.Frenada("10.0.0.2"));    // otra IP no se ve afectada
    }

    [Fact]
    public void ElMinutoSiguienteEmpiezaDeCero()
    {
        var reloj = new Reloj(InicioDeMinuto.AddSeconds(50));
        var freno = new FrenoLlavesInvalidas(2, reloj);
        freno.RegistrarFallo("10.0.0.1");
        freno.RegistrarFallo("10.0.0.1");
        Assert.True(freno.Frenada("10.0.0.1"));
        Assert.Equal(10, freno.SegundosParaReintentar);

        reloj.Ahora = InicioDeMinuto.AddSeconds(61);
        Assert.False(freno.Frenada("10.0.0.1"));
        freno.RegistrarFallo("10.0.0.1");
        Assert.False(freno.Frenada("10.0.0.1"));
    }
}
