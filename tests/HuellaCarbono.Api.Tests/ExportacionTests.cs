using System.Text;
using ClosedXML.Excel;
using HuellaCarbono.Api.Exportacion;

namespace HuellaCarbono.Api.Tests;

public class ExportacionTests
{
    private static FilaInforme Fila(long id, string alcance, decimal? kg, string? referencia = "FAC-001") => new(
        id, alcance, $"Categoría {alcance}", "Planta Norte",
        new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 31), 1000m, "l", referencia, "borrador", kg);

    private static InformeInventario Informe(params FilaInforme[] filas) => new(
        "Acme", 2025, false, new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero), filas);

    // --- Resumen ---

    [Fact]
    public void ResumenSumaPorAlcanceEnToneladas()
    {
        var informe = Informe(Fila(1, "1", 2680m), Fila(2, "1", 1014.4899m), Fila(3, "2", 1750m));

        Assert.Equal(3.6944899m, informe.PorAlcance.Single(a => a.Alcance == "1").TCo2e);
        Assert.Equal(1.75m, informe.PorAlcance.Single(a => a.Alcance == "2").TCo2e);
        Assert.Equal(5.4444899m, informe.TotalTCo2e);
    }

    [Fact]
    public void ResumenIncluyeLosTresAlcancesAunqueEstenVacios()
    {
        var informe = Informe(Fila(1, "2", 500m));

        Assert.Equal(["1", "2", "3"], informe.PorAlcance.Select(a => a.Alcance));
        Assert.Equal(0m, informe.PorAlcance[0].TCo2e);
        Assert.Equal(0, informe.PorAlcance[0].Registros);
    }

    [Fact]
    public void RegistrosSinCalculoNoSumanPeroSeCuentan()
    {
        var informe = Informe(Fila(1, "1", 1000m), Fila(2, "1", null));

        Assert.Equal(1m, informe.TotalTCo2e);
        Assert.Equal(1, informe.SinCalculo);
        Assert.Equal(2, informe.PorAlcance[0].Registros);
    }

    // --- Formato ---

    [Theory]
    [InlineData("xlsx", FormatoExportacion.Xlsx)]
    [InlineData("PDF", FormatoExportacion.Pdf)]
    public void ReconoceFormatos(string texto, FormatoExportacion esperado)
    {
        Assert.True(Formatos.TryParse(texto, out var formato));
        Assert.Equal(esperado, formato);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("csv")]
    [InlineData("xlsx/../x")]
    public void RechazaFormatosDesconocidos(string? texto) => Assert.False(Formatos.TryParse(texto, out _));

    [Fact]
    public void NombreDeArchivoYTipo()
    {
        Assert.Equal("inventario-emisiones-2025.xlsx", Formatos.NombreArchivo(Informe(), FormatoExportacion.Xlsx));
        Assert.Equal("inventario-emisiones-2025.pdf", Formatos.NombreArchivo(Informe(), FormatoExportacion.Pdf));
        Assert.Equal("application/pdf", Formatos.TipoContenido(FormatoExportacion.Pdf));
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            Formatos.TipoContenido(FormatoExportacion.Xlsx));
    }

    // --- Excel ---

    private static XLWorkbook AbrirExcel(InformeInventario informe) =>
        new(new MemoryStream(ExportadorExcel.Generar(informe)));

    [Fact]
    public void ExcelTieneHojasResumenYRegistros()
    {
        using var libro = AbrirExcel(Informe(Fila(1, "1", 2680m)));

        Assert.Equal(["Resumen", "Registros"], libro.Worksheets.Select(h => h.Name));
    }

    [Fact]
    public void ExcelRegistrosTieneEncabezadoYUnaFilaPorRegistro()
    {
        using var libro = AbrirExcel(Informe(Fila(1, "1", 2680m), Fila(2, "2", null)));
        var hoja = libro.Worksheet("Registros");

        Assert.Equal("N.º", hoja.Cell(1, 1).GetString());
        Assert.Equal("kg CO2e", hoja.Row(1).Cells(true).Last().GetString());
        Assert.Equal(3, hoja.LastRowUsed()!.RowNumber());

        // Las cifras van como números (no texto) para poder sumarlas en Excel.
        var kg = hoja.Cell(2, 11);
        Assert.Equal(XLDataType.Number, kg.DataType);
        Assert.Equal(2680d, kg.GetDouble());
        Assert.Equal(XLDataType.DateTime, hoja.Cell(2, 5).DataType);

        // Sin cálculo: celda vacía, no cero.
        Assert.True(hoja.Cell(3, 11).IsEmpty());
    }

    [Fact]
    public void ExcelResumenMuestraTotalPorAlcance()
    {
        using var libro = AbrirExcel(Informe(Fila(1, "1", 2680m), Fila(2, "3", 320m)));
        var hoja = libro.Worksheet("Resumen");
        var celdas = hoja.CellsUsed().ToList();

        Assert.Contains(celdas, c => c.GetString() == "Acme");
        var total = celdas.Single(c => c.GetString() == "Total").CellRight(2);
        Assert.Equal(3d, total.GetDouble());
    }

    [Fact]
    public void ExcelGuardaComoTextoLoQuePareceFormula()
    {
        using var libro = AbrirExcel(Informe(Fila(1, "1", 1m, referencia: "=HYPERLINK(\"http://x\")")));
        var celda = libro.Worksheet("Registros").Cell(2, 9);

        Assert.False(celda.HasFormula);
        Assert.Equal("=HYPERLINK(\"http://x\")", celda.GetString());
    }

    // --- PDF ---

    [Fact]
    public void PdfEsUnDocumentoPdf()
    {
        var bytes = ExportadorPdf.Generar(Informe(Fila(1, "1", 2680m), Fila(2, "2", null)));

        Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
    }

    [Fact]
    public void PdfAguantaMuchosRegistrosYUnPeriodoVacio()
    {
        var muchas = Enumerable.Range(1, 400).Select(i => Fila(i, ((i % 3) + 1).ToString(), i)).ToArray();

        Assert.True(ExportadorPdf.Generar(Informe(muchas)).Length > 0);
        Assert.True(ExportadorPdf.Generar(Informe()).Length > 0);
    }

    [Fact]
    public void PdfSinNingunCalculoNoFalla()
    {
        // Total 0: la barra proporcional por alcance no tiene tramos que dibujar.
        var bytes = ExportadorPdf.Generar(Informe(Fila(1, "1", null), Fila(2, "3", null)));

        Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
    }
}
