using System.Net;
using HuellaCarbono.Api.Facturas;
using HuellaCarbono.Api.Seguridad;

namespace HuellaCarbono.Api.Tests;

// SPEC-conexion-lectura.md: Huella no debe conectarse a redes internas ni aceptar nombres de vista arbitrarios.
public class RedPermitidaTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.10")]
    [InlineData("169.254.169.254")]   // metadatos de la nube
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("::1")]
    [InlineData("fd00:ec2::254")]     // metadatos de AWS por IPv6
    [InlineData("fe80::1")]
    [InlineData("::ffff:10.0.0.1")]   // IPv4 privada escrita como IPv6
    public void DireccionesInternasSonReservadas(string ip) => Assert.True(RedPermitida.EsReservada(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("172.32.0.1")]        // justo fuera de 172.16/12
    [InlineData("52.95.110.1")]
    [InlineData("2606:4700::1111")]
    [InlineData("::ffff:8.8.8.8")]
    public void DireccionesPublicasSePermiten(string ip) => Assert.False(RedPermitida.EsReservada(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.5")]
    public async Task ResolverRechazaRedesInternasSalvoQueSePermitan(string host)
    {
        var error = await Assert.ThrowsAsync<ErrorLectura>(() => RedPermitida.ResolverAsync(host, false, CancellationToken.None));
        Assert.Equal("red_no_permitida", error.Codigo);
        await RedPermitida.ResolverAsync(host, true, CancellationToken.None);
    }

    [Theory]
    [InlineData("huella_facturas", "\"huella_facturas\"")]
    [InlineData("erp.HuellaFacturas", "\"erp\".\"HuellaFacturas\"")]
    [InlineData(" vista_1 ", "\"vista_1\"")]
    [InlineData("factura; drop table factura", null)]
    [InlineData("a.b.c", null)]
    [InlineData("\"vista\"", null)]
    [InlineData("1vista", null)]
    [InlineData("", null)]
    public void SoloSeAceptanNombresDeVistaSimples(string vista, string? citada) =>
        Assert.Equal(citada, FuenteLectura.CitarVista(vista));
}
