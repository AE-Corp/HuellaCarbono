using System.Text;

namespace HuellaCarbono.Api.Tests;

public class ReglasEvidenciaTests
{
    private static byte[] Texto(string s) => Encoding.UTF8.GetBytes(s);

    [Fact]
    public void ReconoceLosFormatosDeRespaldo()
    {
        Assert.Equal("application/pdf", ReglasEvidencia.Tipo(Texto("%PDF-1.7\n...")));
        Assert.Equal("image/png", ReglasEvidencia.Tipo([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0]));
        Assert.Equal("image/jpeg", ReglasEvidencia.Tipo([0xFF, 0xD8, 0xFF, 0xE0, 0, 0]));
        Assert.Equal("image/webp", ReglasEvidencia.Tipo(Texto("RIFF\0\0\0\0WEBPVP8 ")));
    }

    [Theory]
    [InlineData("<?xml version=\"1.0\"?><DTE/>")]
    [InlineData("\uFEFF<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><EnvioDTE/>")]
    [InlineData("  \r\n<EnvioDTE version=\"1.0\"></EnvioDTE>")]
    public void ReconoceUnXml(string contenido) =>
        Assert.Equal("application/xml", ReglasEvidencia.Tipo(Texto(contenido)));

    [Theory]
    [InlineData("factura en texto plano")]
    [InlineData("<?xml version=\"1.0\"?><svg xmlns=\"http://www.w3.org/2000/svg\"><script/></svg>")]
    [InlineData("<svg onload=\"alert(1)\"></svg>")]
    [InlineData("<!DOCTYPE html><html><body></body></html>")]
    [InlineData("<html><script>alert(1)</script></html>")]
    [InlineData("PK\u0003\u0004 un zip o un .xlsx")]
    [InlineData("<")]
    public void RechazaLoDemas(string contenido) => Assert.Null(ReglasEvidencia.Tipo(Texto(contenido)));

    [Theory]
    [InlineData("factura 123.pdf", "application/pdf", "factura 123.pdf")]
    [InlineData("C:\\Users\\ana\\Escritorio\\boleta.pdf", "application/pdf", "boleta.pdf")]
    [InlineData("../../etc/passwd", "application/xml", "passwd.xml")]
    [InlineData("medidor.pdf", "image/jpeg", "medidor.jpg")]      // la extensión sigue al contenido real
    [InlineData("dte\"<1>.xml", "application/xml", "dte1.xml")]
    [InlineData("", "application/pdf", "evidencia.pdf")]
    [InlineData(null, "image/png", "evidencia.png")]
    public void LimpiaElNombre(string? original, string tipo, string esperado) =>
        Assert.Equal(esperado, ReglasEvidencia.Nombre(original, tipo));

    [Fact]
    public void AcortaLosNombresLargosConservandoLaExtension()
    {
        var nombre = ReglasEvidencia.Nombre(new string('a', 400) + ".pdf", "application/pdf");

        Assert.Equal(ReglasEvidencia.LargoMaximoNombre, nombre.Length);
        Assert.EndsWith(".pdf", nombre);
    }
}
