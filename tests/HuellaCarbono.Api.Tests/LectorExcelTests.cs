using ClosedXML.Excel;
using HuellaCarbono.Api.Importacion;

namespace HuellaCarbono.Api.Tests;

public class LectorExcelTests
{
    private static byte[] Libro(Action<IXLWorksheet> llenar, string hoja = "Hoja1", Action<XLWorkbook>? extra = null)
    {
        using var libro = new XLWorkbook();
        llenar(libro.AddWorksheet(hoja));
        extra?.Invoke(libro);
        using var salida = new MemoryStream();
        libro.SaveAs(salida);
        return salida.ToArray();
    }

    [Fact]
    public void ConvierteCeldasConTipoSinAmbiguedad()
    {
        var bytes = Libro(h =>
        {
            h.Cell(1, 1).Value = "fecha";
            h.Cell(1, 2).Value = "cantidad";
            h.Cell(1, 3).Value = "documento";
            h.Cell(2, 1).Value = new DateTime(2026, 3, 1);
            h.Cell(2, 2).Value = 1.234;       // número de Excel: uno coma dos tres cuatro, no mil doscientos
            h.Cell(2, 3).Value = 12345;       // factura escrita como número
            h.Cell(3, 1).Value = "01/04/2026"; // fecha escrita como texto
            h.Cell(3, 2).FormulaA1 = "=1000+500";
        });

        var filas = LectorExcel.Leer(bytes);

        Assert.Equal(["2026-03-01", "1,234", "12345"], filas[1].Celdas);
        Assert.Equal("01/04/2026", filas[2].Celdas[0]);
        Assert.Equal("1500", filas[2].Celdas[1]);
    }

    [Fact]
    public void UsaLosNumerosDeFilaDeExcelYOmiteFilasVacias()
    {
        var bytes = Libro(h =>
        {
            h.Cell(3, 2).Value = "a";
            h.Cell(3, 3).Value = "b";
            h.Cell(5, 2).Value = "1";
            h.Cell(5, 3).Value = "2";
        });

        var filas = LectorExcel.Leer(bytes);

        Assert.Equal([3, 5], filas.Select(f => f.Numero));
        Assert.Equal(["1", "2"], filas[1].Celdas); // desde la primera columna usada
    }

    [Fact]
    public void PrefiereLaHojaRegistros()
    {
        var bytes = Libro(h => h.Cell(1, 1).Value = "instrucciones", "Instrucciones",
            l => l.AddWorksheet("Registros").Cell(1, 1).Value = "instalacion");

        Assert.Equal("instalacion", LectorExcel.Leer(bytes)[0].Celdas[0]);
    }

    [Fact]
    public void RechazaLoQueNoEsXlsx()
    {
        var ex = Assert.Throws<ArchivoInvalidoException>(() => LectorExcel.Leer("instalacion;categoria"u8.ToArray()));
        Assert.Contains(".xlsx", ex.Message);
    }

    [Fact]
    public void ElValidadorUsaElNumeroDeFilaDeExcelEnLosErrores()
    {
        var bytes = Libro(h =>
        {
            string[] cab = ["instalacion", "categoria", "fecha_inicio", "fecha_fin", "cantidad", "unidad"];
            for (var i = 0; i < cab.Length; i++) h.Cell(2, i + 1).Value = cab[i];
            h.Cell(4, 1).Value = "No existe";
            h.Cell(4, 2).Value = "S2_ELEC";
            h.Cell(4, 3).Value = new DateTime(2026, 3, 1);
            h.Cell(4, 4).Value = new DateTime(2026, 3, 31);
            h.Cell(4, 5).Value = 10;
            h.Cell(4, 6).Value = "kwh";
        });
        var ctx = new ContextoImportacion(2026, [], [new(2, "S2_ELEC", "Electricidad")], []);

        var e = Assert.Single(ValidadorImportacion.Validar(LectorExcel.Leer(bytes), ctx).Errores);

        Assert.Equal(4, e.Fila);
        Assert.Equal("instalacion", e.Columna);
    }
}
