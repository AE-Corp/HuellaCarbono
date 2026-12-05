using System.Diagnostics;
using System.Text;
using HuellaCarbono.Api.Facturas;

namespace HuellaCarbono.Api.Tests;

// SPEC-lector-dte.md. Las muestras son sintéticas (RUT y empresas ficticios) y siguen el formato del SII;
// se regeneran con el script descrito en docs/dte.md.
public class LectorDteTests
{
    private static byte[] Muestra(string nombre) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Muestras", "dte", nombre));

    private static DocumentoDte UnicoDocumento(string muestra)
    {
        var r = LectorDte.Leer(Muestra(muestra));
        Assert.Empty(r.Errores);
        return Assert.Single(r.Documentos);
    }

    private static ErrorDte UnicoError(ResultadoLecturaDte r)
    {
        Assert.Empty(r.Documentos);
        return Assert.Single(r.Errores);
    }

    [Fact]
    public void FacturaDeElectricidadTraeTodosLosCampos()
    {
        var d = UnicoDocumento("factura-electricidad.xml");

        Assert.Equal(0, d.Indice);
        Assert.Equal(33, d.Tipo);
        Assert.Equal("Factura electrónica", d.NombreTipo);
        Assert.Equal(1001, d.Folio);
        Assert.Equal(new DateOnly(2026, 2, 5), d.FechaEmision);
        Assert.Equal(new DateOnly(2026, 2, 25), d.FechaVencimiento);
        Assert.Equal(new DateOnly(2026, 1, 1), d.PeriodoDesde);
        Assert.Equal(new DateOnly(2026, 1, 31), d.PeriodoHasta);
        Assert.Equal("76111111-6/33/1001", d.Clave);
        Assert.False(d.EsNotaDeCredito);

        // ISO-8859-1 con tildes y ñ, leído sin perder caracteres.
        Assert.Equal(new ParteDte("76111111-6", "Distribuidora Eléctrica Ñuble Demo S.A.", "Distribución de energía eléctrica"), d.Emisor);
        Assert.Equal(new ParteDte("77222222-K", "Compañía Demo SpA", "Manufactura", "CLI-0045871", "Camino a Ñipas km 4", "Ránquil"), d.Receptor);
        Assert.Equal(new TotalesDte(100000m, null, 19000m, 119000m), d.Totales);

        Assert.Equal(2, d.Items.Count);
        var energia = d.Items[0];
        Assert.Equal(1, energia.Linea);
        Assert.Equal("Consumo energía activa", energia.Nombre);
        Assert.Equal("Medidor N.º 99887766 · lectura 45.210 a 46.444,5", energia.Descripcion);
        Assert.Equal(1234.5m, energia.Cantidad);
        Assert.Equal("KWH", energia.UnidadOriginal);
        Assert.Equal("kwh", energia.Unidad);
        Assert.Equal(65.43m, energia.PrecioUnitario);
        Assert.Equal(80773m, energia.Monto);
        Assert.Equal([new CodigoItem("INT1", "EA-01")], energia.Codigos);

        // Unidad desconocida: se conserva el original y no es un error.
        Assert.Equal("UN", d.Items[1].UnidadOriginal);
        Assert.Null(d.Items[1].Unidad);
        Assert.Empty(d.Referencias);
    }

    [Fact]
    public void EnvioConVariosDteLeeLosBuenosEInformaElMalo()
    {
        var r = LectorDte.Leer(Muestra("envio-3-dte.xml"));

        Assert.Equal([0, 2], r.Documentos.Select(d => d.Indice));
        Assert.Equal([3001L, 3003L], r.Documentos.Select(d => d.Folio));
        var error = Assert.Single(r.Errores);
        Assert.Equal(new ErrorDte("campo_faltante", "Falta el campo «Folio».", 1, "Folio"), error);
    }

    [Fact]
    public void FacturaSinNamespaceConDecimalesExactos()
    {
        var d = UnicoDocumento("factura-combustible-sin-namespace.xml");
        var item = Assert.Single(d.Items);
        Assert.Equal("Petróleo diésel", item.Nombre);
        Assert.Equal(523.125m, item.Cantidad);
        Assert.Equal("l", item.Unidad);
        Assert.Equal("76333333-7", d.Emisor.Rut);
    }

    [Fact]
    public void NotaDeCreditoTraeSusReferencias()
    {
        var d = UnicoDocumento("nota-credito.xml");
        Assert.True(d.EsNotaDeCredito);
        Assert.False(d.EsNotaDeDebito);
        Assert.Equal("Nota de crédito electrónica", d.NombreTipo);
        var referencia = Assert.Single(d.Referencias);
        Assert.Equal(new ReferenciaDte(1, "33", "1001", new DateOnly(2026, 2, 5), 3, "Corrige lectura de medidor"), referencia);
        Assert.Equal("kwh", d.Items[0].Unidad);   // «kWh» también se reconoce
    }

    [Fact]
    public void FacturaExentaSinNetoNiIva()
    {
        var d = UnicoDocumento("factura-exenta.xml");
        Assert.Equal(34, d.Tipo);
        Assert.Equal(new TotalesDte(null, 150000m, null, 150000m), d.Totales);
        Assert.Equal("km", d.Items[0].Unidad);
    }

    [Fact]
    public void BoletaUsaLosNombresDeCampoDeBoletas()
    {
        var d = UnicoDocumento("boleta.xml");
        Assert.Equal(39, d.Tipo);
        Assert.Equal("Estación de Servicio Demo", d.Emisor.RazonSocial);
        Assert.Equal("Venta de combustibles", d.Emisor.Giro);
        Assert.Equal("66666666-6", d.Receptor.Rut);
        Assert.Equal(30.12m, d.Items[0].Cantidad);
        Assert.Equal("l", d.Items[0].Unidad);   // «Litros»
    }

    [Fact]
    public void ItemSinCantidadNoEsError()
    {
        var item = Assert.Single(UnicoDocumento("item-sin-cantidad.xml").Items);
        Assert.Null(item.Cantidad);
        Assert.Null(item.UnidadOriginal);
        Assert.Null(item.Unidad);
        Assert.Equal("Consumo del período: 812 m3", item.Descripcion);
    }

    [Fact]
    public void RutConDigitoIncorrectoEsError()
    {
        var error = UnicoError(LectorDte.Leer(Muestra("rut-invalido.xml")));
        Assert.Equal("rut_invalido", error.Codigo);
        Assert.Equal("RUTEmisor", error.Campo);
        Assert.Equal(0, error.Indice);
    }

    [Theory]
    [InlineData("xxe.xml")]
    [InlineData("billion-laughs.xml")]
    public void XmlConDtdNoSeAcepta(string muestra)
    {
        var reloj = Stopwatch.StartNew();
        var error = UnicoError(LectorDte.Leer(Muestra(muestra)));
        Assert.Equal("xml_no_permitido", error.Codigo);
        Assert.Null(error.Indice);
        Assert.True(reloj.ElapsedMilliseconds < 1000, "Debe rechazarse de inmediato, sin expandir entidades.");
    }

    [Fact]
    public void ArchivosQueNoSonDte()
    {
        Assert.Equal("archivo_vacio", UnicoError(LectorDte.Leer([])).Codigo);
        Assert.Equal("no_es_xml", UnicoError(LectorDte.Leer("%PDF-1.7\n%âãÏÓ\n1 0 obj"u8)).Codigo);
        Assert.Equal("no_es_xml", UnicoError(LectorDte.Leer("hola, esto no es XML"u8)).Codigo);
        Assert.Equal("no_es_xml", UnicoError(LectorDte.Leer("<DTE><Documento>"u8)).Codigo);   // incompleto
        Assert.Equal("no_es_dte", UnicoError(LectorDte.Leer(Muestra("no-es-dte.xml"))).Codigo);
        Assert.Equal("no_es_dte", UnicoError(LectorDte.Leer("<EnvioDTE><SetDTE/></EnvioDTE>"u8)).Codigo);
        Assert.Equal("archivo_grande", UnicoError(LectorDte.Leer(new byte[LectorDte.TamanoMaximo + 1])).Codigo);
    }

    [Fact]
    public void CamposConFormatoInvalido()
    {
        var xml = Encoding.UTF8.GetString(Muestra("factura-combustible-sin-namespace.xml"))
            .Replace("<FchEmis>2026-02-05</FchEmis>", "<FchEmis>05/02/2026</FchEmis>")
            .Replace("<QtyItem>523.125</QtyItem>", "<QtyItem>523,125</QtyItem>")
            .Replace("<TipoDTE>33</TipoDTE>", "<TipoDTE>XX</TipoDTE>");
        var r = LectorDte.Leer(Encoding.UTF8.GetBytes(xml));
        Assert.Empty(r.Documentos);
        Assert.Equal(["FchEmis", "QtyItem", "TipoDTE"], r.Errores.Select(e => e.Campo).Order());
        Assert.All(r.Errores, e => Assert.Equal("campo_invalido", e.Codigo));
    }

    [Fact]
    public void EnvioConDemasiadosDocumentos()
    {
        var dte = "<DTE><Documento/></DTE>";
        var xml = $"<EnvioDTE><SetDTE>{string.Concat(Enumerable.Repeat(dte, LectorDte.DocumentosMaximos + 1))}</SetDTE></EnvioDTE>";
        Assert.Equal("demasiados_documentos", UnicoError(LectorDte.Leer(Encoding.UTF8.GetBytes(xml))).Codigo);
    }

    [Fact]
    public void EnvioGrandeSeLeeRapido()
    {
        // ~1,9 MB: el mismo DTE repetido hasta casi el máximo de tamaño y de documentos.
        var envio = Encoding.Latin1.GetString(Muestra("envio-3-dte.xml"));
        var inicio = envio.IndexOf("<DTE ", StringComparison.Ordinal);
        var fin = envio.IndexOf("</DTE>", inicio, StringComparison.Ordinal) + "</DTE>".Length;
        // Cada DTE con 10 ítems extra, para que 500 documentos (el máximo) pesen cerca de 2 MB.
        var detalle = "<Detalle><NroLinDet>3</NroLinDet><NmbItem>Cargo por potencia en horas de punta</NmbItem>" +
            "<DscItem>Ítem de relleno para la prueba de rendimiento</DscItem><QtyItem>12.5</QtyItem><UnmdItem>KW</UnmdItem><MontoItem>1000</MontoItem></Detalle>";
        var dte = envio[inicio..fin].Replace("<TED ", string.Concat(Enumerable.Repeat(detalle, 10)) + "<TED ");
        var veces = Math.Min(LectorDte.DocumentosMaximos, (LectorDte.TamanoMaximo - 2000) / Encoding.Latin1.GetByteCount(dte));
        var xml = envio[..inicio] + string.Concat(Enumerable.Repeat(dte, veces)) + envio[envio.IndexOf("</SetDTE>", StringComparison.Ordinal)..];
        var bytes = Encoding.Latin1.GetBytes(xml);
        Assert.True(bytes.Length is > 1_800_000 and <= LectorDte.TamanoMaximo, $"La entrada pesa {bytes.Length:N0} bytes.");

        LectorDte.Leer(bytes);   // calentamiento
        var reloj = Stopwatch.StartNew();
        var r = LectorDte.Leer(bytes);
        reloj.Stop();
        Assert.Equal(veces, r.Documentos.Count);
        Assert.True(reloj.ElapsedMilliseconds < 500, $"Tardó {reloj.ElapsedMilliseconds} ms.");
    }

    // Criterio de éxito 2: ninguna entrada produce una excepción. Mutaciones de las muestras (bytes cambiados,
    // cortados o borrados) y bytes al azar; semilla fija para que una falla se pueda reproducir.
    [Fact]
    public void NingunaEntradaProduceExcepcion()
    {
        var azar = new Random(20261203);
        var muestras = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Muestras", "dte"))
            .Select(File.ReadAllBytes).ToArray();
        for (var i = 0; i < 1000; i++)
        {
            byte[] entrada;
            if (i % 10 == 0)
            {
                entrada = new byte[azar.Next(1, 4000)];
                azar.NextBytes(entrada);
            }
            else
            {
                entrada = (byte[])muestras[azar.Next(muestras.Length)].Clone();
                switch (azar.Next(3))
                {
                    case 0:
                        for (var j = 0; j < azar.Next(1, 20); j++) entrada[azar.Next(entrada.Length)] = (byte)azar.Next(256);
                        break;
                    case 1:
                        entrada = entrada[..azar.Next(entrada.Length)];
                        break;
                    default:
                        var desde = azar.Next(entrada.Length);
                        entrada = [.. entrada[..desde], .. entrada[Math.Min(entrada.Length, desde + azar.Next(1, 200))..]];
                        break;
                }
            }

            var r = LectorDte.Leer(entrada);   // no debe lanzar
            Assert.True(r.Documentos.Count + r.Errores.Count > 0, $"Entrada {i}: sin documentos ni errores.");
        }
    }
}
