using ClosedXML.Excel;

namespace HuellaCarbono.Api.Exportacion;

// Libro con dos hojas: Resumen (totales por alcance) y Registros (una fila por registro de actividad).
// Las cifras y fechas se escriben como números y fechas para que se puedan sumar y filtrar en Excel.
// Los textos se asignan como texto: un valor que empieza con "=" nunca se convierte en fórmula.
public static class ExportadorExcel
{
    private const string FormatoKg = "#,##0.00";
    private const string FormatoT = "#,##0.000";
    private const string FormatoCantidad = "#,##0.###";
    private const string FormatoFecha = "dd/mm/yyyy";

    private static readonly string[] Encabezados =
        ["N.º", "Alcance", "Categoría", "Instalación", "Desde", "Hasta", "Cantidad", "Unidad", "Documento", "Estado", "kg CO2e"];

    public static byte[] Generar(InformeInventario informe)
    {
        using var libro = new XLWorkbook();
        HojaResumen(libro.AddWorksheet("Resumen"), informe);
        HojaRegistros(libro.AddWorksheet("Registros"), informe);

        using var salida = new MemoryStream();
        libro.SaveAs(salida);
        return salida.ToArray();
    }

    private static void HojaResumen(IXLWorksheet hoja, InformeInventario informe)
    {
        hoja.Cell(1, 1).Value = $"Inventario de emisiones {informe.Anio}";
        hoja.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);

        hoja.Cell(2, 1).Value = "Organización";
        hoja.Cell(2, 2).Value = informe.Organizacion;
        hoja.Cell(3, 1).Value = "Período";
        hoja.Cell(3, 2).Value = informe.Bloqueado ? $"{informe.Anio} (bloqueado)" : informe.Anio.ToString();
        hoja.Cell(4, 1).Value = "Generado";
        hoja.Cell(4, 2).Value = informe.GeneradoEn.UtcDateTime;
        hoja.Cell(4, 2).Style.DateFormat.Format = "dd/mm/yyyy hh:mm \"UTC\"";
        hoja.Range(2, 1, 4, 1).Style.Font.SetBold();

        const int inicio = 6;
        hoja.Cell(inicio, 1).Value = "Alcance";
        hoja.Cell(inicio, 2).Value = "Registros";
        hoja.Cell(inicio, 3).Value = "t CO2e";
        EstiloEncabezado(hoja.Range(inicio, 1, inicio, 3));

        var fila = inicio + 1;
        foreach (var a in informe.PorAlcance)
        {
            hoja.Cell(fila, 1).Value = a.Nombre;
            hoja.Cell(fila, 2).Value = a.Registros;
            hoja.Cell(fila, 3).Value = a.TCo2e;
            fila++;
        }
        hoja.Cell(fila, 1).Value = "Total";
        hoja.Cell(fila, 2).Value = informe.Registros.Count;
        hoja.Cell(fila, 3).Value = informe.TotalTCo2e;
        hoja.Range(fila, 1, fila, 3).Style.Font.SetBold().Border.SetTopBorder(XLBorderStyleValues.Thin);
        hoja.Range(inicio + 1, 3, fila, 3).Style.NumberFormat.Format = FormatoT;

        if (informe.SinCalculo > 0)
        {
            hoja.Cell(fila + 2, 1).Value =
                $"{informe.SinCalculo} registro(s) sin cálculo vigente no suman en el total. Recalcula el período para incluirlos.";
            hoja.Cell(fila + 2, 1).Style.Font.SetItalic();
        }

        hoja.Column(1).Width = 38;
        hoja.Column(2).Width = 14;
        hoja.Column(3).Width = 14;
    }

    private static void HojaRegistros(IXLWorksheet hoja, InformeInventario informe)
    {
        for (var c = 0; c < Encabezados.Length; c++) hoja.Cell(1, c + 1).Value = Encabezados[c];
        EstiloEncabezado(hoja.Range(1, 1, 1, Encabezados.Length));

        var fila = 2;
        foreach (var r in informe.Registros)
        {
            hoja.Cell(fila, 1).Value = r.Id;
            hoja.Cell(fila, 2).Value = r.Alcance;
            hoja.Cell(fila, 3).Value = r.Categoria;
            hoja.Cell(fila, 4).Value = r.Instalacion;
            hoja.Cell(fila, 5).Value = r.FechaInicio.ToDateTime(TimeOnly.MinValue);
            hoja.Cell(fila, 6).Value = r.FechaFin.ToDateTime(TimeOnly.MinValue);
            hoja.Cell(fila, 7).Value = r.Cantidad;
            hoja.Cell(fila, 8).Value = r.Unidad;
            hoja.Cell(fila, 9).Value = r.ReferenciaDoc ?? "";
            hoja.Cell(fila, 10).Value = InformeInventario.NombreEstado(r.Estado);
            if (r.KgCo2e is { } kg) hoja.Cell(fila, 11).Value = kg;
            fila++;
        }

        if (informe.Registros.Count > 0)
        {
            var ultima = fila - 1;
            hoja.Range(2, 5, ultima, 6).Style.DateFormat.Format = FormatoFecha;
            hoja.Range(2, 7, ultima, 7).Style.NumberFormat.Format = FormatoCantidad;
            hoja.Range(2, 11, ultima, 11).Style.NumberFormat.Format = FormatoKg;
            hoja.Range(1, 1, ultima, Encabezados.Length).SetAutoFilter();
        }

        hoja.SheetView.FreezeRows(1);
        hoja.Columns(1, Encabezados.Length).AdjustToContents(1, Math.Min(fila, 500));
    }

    private static void EstiloEncabezado(IXLRange rango)
    {
        rango.Style.Font.SetBold();
        rango.Style.Fill.SetBackgroundColor(XLColor.FromHtml("#E6ECE9"));
        rango.Style.Border.SetBottomBorder(XLBorderStyleValues.Thin);
    }
}
