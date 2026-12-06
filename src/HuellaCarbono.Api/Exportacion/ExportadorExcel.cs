using ClosedXML.Excel;

namespace HuellaCarbono.Api.Exportacion;

public static class ExportadorExcel
{
    private const string FormatoKg = "#,##0.00";
    private const string FormatoT = "#,##0.000";
    private const string FormatoCantidad = "#,##0.###";
    private const string FormatoFecha = "dd/mm/yyyy";
    private const string FormatoPct = "0.0 %";
    private const string FormatoFactor = "#,##0.0#####";

    private static readonly string[] Encabezados =
        ["N.º", "Alc.", "Categoría", "Instalación", "Desde", "Hasta", "Cantidad", "Unidad", "Documento", "Estado", "kg CO2e",
         "Factor (kg CO2e/unidad)", "Unidad del factor", "Fuente", "Evidencias"];

    // Columnas del factor en la hoja Registros (después de kg CO2e).
    private const int ColFactor = 12, ColUnidadFactor = 13, ColFuente = 14, ColEvidencias = 15;

    private static XLColor C(string hex) => XLColor.FromHtml(hex);

    public static byte[] Generar(InformeInventario informe)
    {
        using var libro = new XLWorkbook();
        libro.Style.Font.FontName = "Calibri";
        libro.Style.Font.FontSize = 11;
        libro.Style.Font.FontColor = C(Paleta.Tinta);

        HojaResumen(libro.AddWorksheet("Resumen"), informe);
        HojaRegistros(libro.AddWorksheet("Registros"), informe);
        HojaFuentes(libro.AddWorksheet("Fuentes"), informe);

        using var salida = new MemoryStream();
        libro.SaveAs(salida);
        return salida.ToArray();
    }

    // --- Resumen ---

    private const int ColUltima = 5; // A..E

    private static void HojaResumen(IXLWorksheet hoja, InformeInventario informe)
    {
        hoja.SetTabColor(C(Paleta.Tinta));
        hoja.ShowGridLines = false;
        hoja.Column(1).Width = 9;
        hoja.Column(2).Width = 34;
        hoja.Column(3).Width = 12;
        hoja.Column(4).Width = 18;
        hoja.Column(5).Width = 24;

        // Banda oscura (filas 1 a 5)
        var banda = hoja.Range(1, 1, 5, ColUltima);
        banda.Style.Fill.SetBackgroundColor(C(Paleta.Tinta));
        hoja.Row(1).Height = 8;
        hoja.Row(5).Height = 8;

        var generado = informe.GeneradoEn.UtcDateTime.ToString(@"dd\/MM\/yyyy HH:mm", InformeInventario.Cultura);
        LineaBanda(hoja, 2, "INFORME DE HUELLA DE CARBONO", Paleta.BandaEtiqueta, 9, negrita: true, alto: 16);
        LineaBanda(hoja, 3, $"Inventario de emisiones {informe.Anio}", "#FFFFFF", 18, negrita: true, alto: 28);
        LineaBanda(hoja, 4, $"{informe.Organizacion} · Período {informe.Anio} {informe.EstadoPeriodo} · Generado el {generado} UTC",
            Paleta.BandaSecundario, 10, negrita: false, alto: 18);

        var bloqueTotal = hoja.Range(7, 1, 8, ColUltima);
        bloqueTotal.Style.Fill.SetBackgroundColor(C(Paleta.FondoTotal));
        hoja.Range(7, 1, 7, ColUltima).Merge();
        hoja.Cell(7, 1).Value = "Total del período";
        hoja.Cell(7, 1).Style.Font.SetFontColor(C(Paleta.Alcances["1"].Texto)).Font.SetBold();
        hoja.Cell(7, 1).Style.Alignment.SetIndent(1);
        hoja.Range(8, 1, 8, ColUltima).Merge();
        hoja.Cell(8, 1).Value = informe.TotalTCo2e;
        hoja.Cell(8, 1).Style.NumberFormat.Format = FormatoT + " \"t CO2e\"";
        hoja.Cell(8, 1).Style.Font.SetFontSize(22).Font.SetBold();
        hoja.Cell(8, 1).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Left).Alignment.SetIndent(1);
        hoja.Row(7).Height = 20;
        hoja.Row(8).Height = 34;

        // Tabla por alcance
        const int encabezado = 10;
        string[] titulos = ["Alcance", "Descripción", "Registros", "t CO2e", "% del total"];
        for (var c = 0; c < titulos.Length; c++) hoja.Cell(encabezado, c + 1).Value = titulos[c];
        EstiloEncabezado(hoja.Range(encabezado, 1, encabezado, ColUltima));
        hoja.Range(encabezado, 3, encabezado, ColUltima).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);

        var fila = encabezado + 1;
        foreach (var a in informe.PorAlcance)
        {
            var color = Paleta.Alcances[a.Alcance];
            var pct = informe.TotalTCo2e == 0 ? 0m : a.TCo2e / informe.TotalTCo2e;

            Insignia(hoja.Cell(fila, 1), $"A{a.Alcance}", color.Texto);
            hoja.Cell(fila, 2).Value = a.Nombre.Split(" · ").Last();
            hoja.Cell(fila, 3).Value = a.Registros;
            hoja.Cell(fila, 4).Value = a.TCo2e;
            hoja.Cell(fila, 5).Value = pct;

            var resto = hoja.Range(fila, 2, fila, ColUltima);
            resto.Style.Fill.SetBackgroundColor(C(color.Tinte));
            resto.Style.Border.SetBottomBorder(XLBorderStyleValues.Thin).Border.SetBottomBorderColor(C("#FFFFFF"));
            hoja.Cell(fila, 2).Style.Font.SetBold();
            hoja.Cell(fila, 4).Style.Font.SetBold().Font.SetFontColor(C(color.Texto));
            hoja.Cell(fila, 5).AddConditionalFormat().DataBar(C(color.Banda))
                .Minimum(XLCFContentType.Number, "0").Maximum(XLCFContentType.Number, "1");
            hoja.Row(fila).Height = 22;
            fila++;
        }

        hoja.Range(fila, 1, fila, 2).Merge();
        hoja.Cell(fila, 1).Value = "Total";
        hoja.Cell(fila, 3).Value = informe.Registros.Count;
        hoja.Cell(fila, 4).Value = informe.TotalTCo2e;
        hoja.Cell(fila, 5).Value = informe.TotalTCo2e == 0 ? 0 : 1;
        var total = hoja.Range(fila, 1, fila, ColUltima);
        total.Style.Font.SetBold().Fill.SetBackgroundColor(C(Paleta.FondoTotal));
        total.Style.Border.SetTopBorder(XLBorderStyleValues.Medium).Border.SetTopBorderColor(C(Paleta.Tinta));
        hoja.Cell(fila, 1).Style.Alignment.SetIndent(1);
        hoja.Row(fila).Height = 22;

        hoja.Range(encabezado + 1, 1, fila, ColUltima).Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);
        hoja.Range(encabezado + 1, 4, fila, 4).Style.NumberFormat.Format = FormatoT;
        hoja.Range(encabezado + 1, 5, fila, 5).Style.NumberFormat.Format = FormatoPct;

        var siguiente = fila + 2;
        if (informe.SinCalculo > 0)
        {
            var aviso = hoja.Range(siguiente, 1, siguiente, ColUltima).Merge();
            aviso.Value = $"{informe.SinCalculo} registro(s) sin cálculo vigente no suman en el total " +
                          "(celdas en rojo en la hoja Registros). Recalcula el período para incluirlos.";
            aviso.Style.Fill.SetBackgroundColor(C(Paleta.AlertaFondo));
            aviso.Style.Font.SetFontColor(C(Paleta.Alerta)).Font.SetBold();
            aviso.Style.Alignment.SetWrapText().Alignment.SetVertical(XLAlignmentVerticalValues.Center).Alignment.SetIndent(1);
            hoja.Row(siguiente).Height = 32;
            siguiente += 2;
        }

        if (informe.Registros.Count > 0)
        {
            hoja.Range(siguiente, 1, siguiente, ColUltima).Merge().Value = informe.ResumenEvidencias;
            hoja.Cell(siguiente, 1).Style.Alignment.SetIndent(1);
            siguiente += 2;
        }

        hoja.Cell(siguiente, 1).Value = "El detalle de cada registro (con su cantidad de evidencias) está en la hoja " +
                                        "Registros; las fuentes de los factores, en la hoja Fuentes.";
        hoja.Cell(siguiente, 1).Style.Font.SetItalic().Font.SetFontColor(C(Paleta.TintaSuave));

        Impresion(hoja, informe, horizontal: false);
    }

    private static void LineaBanda(IXLWorksheet hoja, int fila, string texto, string color, double tamano, bool negrita, double alto)
    {
        var rango = hoja.Range(fila, 1, fila, ColUltima).Merge();
        rango.Value = texto;
        rango.Style.Font.SetFontColor(C(color)).Font.SetFontSize(tamano).Font.SetBold(negrita);
        rango.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center).Alignment.SetIndent(1);
        hoja.Row(fila).Height = alto;
    }

    // --- Registros ---

    private static void HojaRegistros(IXLWorksheet hoja, InformeInventario informe)
    {
        hoja.SetTabColor(C(Paleta.Alcances["1"].Texto));
        hoja.ShowGridLines = false;

        for (var c = 0; c < Encabezados.Length; c++) hoja.Cell(1, c + 1).Value = Encabezados[c];
        EstiloEncabezado(hoja.Range(1, 1, 1, Encabezados.Length));
        hoja.Cell(1, 7).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        hoja.Cell(1, 11).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        hoja.Cell(1, ColFactor).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        hoja.Cell(1, ColEvidencias).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        hoja.Cell(1, 2).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);

        var fila = 2;
        foreach (var r in informe.Registros)
        {
            hoja.Cell(fila, 1).Value = r.Id;
            Insignia(hoja.Cell(fila, 2), r.Alcance, Paleta.Alcances.TryGetValue(r.Alcance, out var color) ? color.Texto : Paleta.TintaSuave);
            hoja.Cell(fila, 3).Value = r.Categoria;
            hoja.Cell(fila, 4).Value = r.Instalacion;
            hoja.Cell(fila, 5).Value = r.FechaInicio.ToDateTime(TimeOnly.MinValue);
            hoja.Cell(fila, 6).Value = r.FechaFin.ToDateTime(TimeOnly.MinValue);
            hoja.Cell(fila, 7).Value = r.Cantidad;
            hoja.Cell(fila, 8).Value = r.Unidad;
            hoja.Cell(fila, 9).Value = r.ReferenciaDoc ?? "";
            hoja.Cell(fila, 10).Value = InformeInventario.NombreEstado(r.Estado);
            if (r.KgCo2e is { } kg) hoja.Cell(fila, 11).Value = kg;
            else hoja.Cell(fila, 11).Style.Fill.SetBackgroundColor(C(Paleta.AlertaFondo));
            if (r.Factor is { } f)
            {
                hoja.Cell(fila, ColFactor).Value = f.KgCo2e;
                hoja.Cell(fila, ColUnidadFactor).Value = InformeInventario.UnidadVisible(f.Unidad);
                hoja.Cell(fila, ColFuente).Value = $"[{informe.RefFuente(r)}] {f.Fuente.Nombre} ({f.Fuente.Anio})";
            }
            hoja.Cell(fila, ColEvidencias).Value = r.Evidencias;
            fila++;
        }

        if (informe.Registros.Count > 0)
        {
            var ultima = fila - 1;
            var cuerpo = hoja.Range(2, 1, ultima, Encabezados.Length);
            cuerpo.Style.Border.SetBottomBorder(XLBorderStyleValues.Thin).Border.SetBottomBorderColor(C(Paleta.LineaFila));
            cuerpo.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);
            hoja.Range(2, 1, ultima, 1).Style.Font.SetFontColor(C(Paleta.TintaSuave));
            hoja.Range(2, 10, ultima, 10).Style.Font.SetFontColor(C(Paleta.TintaSuave));
            hoja.Range(2, 5, ultima, 6).Style.DateFormat.Format = FormatoFecha;
            hoja.Range(2, 7, ultima, 7).Style.NumberFormat.Format = FormatoCantidad;
            hoja.Range(2, 11, ultima, 11).Style.NumberFormat.Format = FormatoKg;
            hoja.Range(2, ColFactor, ultima, ColFactor).Style.NumberFormat.Format = FormatoFactor;
            hoja.Range(2, ColUnidadFactor, ultima, ColFuente).Style.Font.SetFontColor(C(Paleta.TintaSuave));
            // Sin respaldo: el 0 queda en gris claro para que resalten los que sí tienen.
            hoja.Range(2, ColEvidencias, ultima, ColEvidencias).Style.NumberFormat.Format = "0;-0;[Color15]0";
            hoja.Range(1, 1, ultima, Encabezados.Length).SetAutoFilter();
            hoja.Rows(2, ultima).Height = 18;
        }

        hoja.SheetView.FreezeRows(1);
        hoja.Columns(1, Encabezados.Length).AdjustToContents(1, Math.Min(fila, 500));
        hoja.Column(2).Width = 6;
        hoja.Column(11).Width = Math.Max(hoja.Column(11).Width, 14);
        hoja.Column(ColFuente).Width = Math.Min(hoja.Column(ColFuente).Width, 60);

        Impresion(hoja, informe, horizontal: true);
        hoja.PageSetup.SetRowsToRepeatAtTop(1, 1);
    }

    // --- Fuentes ---

    // Una fila por fuente citada en Registros (columna Fuente: «[n] …»), con el enlace al documento oficial.
    private static void HojaFuentes(IXLWorksheet hoja, InformeInventario informe)
    {
        hoja.SetTabColor(C(Paleta.TintaSuave));
        hoja.ShowGridLines = false;

        string[] titulos = ["Ref.", "Fuente", "Año", "Versión", "Registros", "Documento", "Observación"];
        for (var c = 0; c < titulos.Length; c++) hoja.Cell(1, c + 1).Value = titulos[c];
        EstiloEncabezado(hoja.Range(1, 1, 1, titulos.Length));

        var fila = 2;
        foreach (var f in informe.Fuentes)
        {
            hoja.Cell(fila, 1).Value = $"[{f.Ref}]";
            hoja.Cell(fila, 2).Value = f.Fuente.Nombre;
            hoja.Cell(fila, 3).Value = f.Fuente.Anio;
            hoja.Cell(fila, 4).Value = f.Fuente.Version;
            hoja.Cell(fila, 5).Value = f.Registros;
            if (f.Fuente.Url is { } url)
            {
                hoja.Cell(fila, 6).Value = url;
                hoja.Cell(fila, 6).SetHyperlink(new XLHyperlink(url));
                hoja.Cell(fila, 6).Style.Font.SetUnderline().Font.SetFontColor(C(Paleta.Alcances["1"].Texto));
            }
            else hoja.Cell(fila, 6).Value = "Sin enlace";

            if (f.SinVerificar)
            {
                hoja.Cell(fila, 7).Value = "Sin verificar: no enlaza a un documento oficial";
                hoja.Cell(fila, 7).Style.Fill.SetBackgroundColor(C(Paleta.AlertaFondo)).Font.SetFontColor(C(Paleta.Alerta));
            }
            else if (f.Propia) hoja.Cell(fila, 7).Value = "Factor propio de la organización";
            fila++;
        }

        if (informe.Fuentes.Count == 0)
        {
            hoja.Cell(2, 1).Value = "Ningún registro tiene cálculo vigente: no hay factores que citar.";
            hoja.Cell(2, 1).Style.Font.SetItalic().Font.SetFontColor(C(Paleta.TintaSuave));
        }
        else
        {
            var cuerpo = hoja.Range(2, 1, fila - 1, titulos.Length);
            cuerpo.Style.Border.SetBottomBorder(XLBorderStyleValues.Thin).Border.SetBottomBorderColor(C(Paleta.LineaFila));
            cuerpo.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);
            hoja.Columns(1, titulos.Length).AdjustToContents();
            hoja.Column(6).Width = Math.Min(hoja.Column(6).Width, 70);
        }

        hoja.SheetView.FreezeRows(1);
        Impresion(hoja, informe, horizontal: true);
    }

    // --- Comunes ---

    private static void EstiloEncabezado(IXLRange rango)
    {
        rango.Style.Font.SetBold();
        rango.Style.Fill.SetBackgroundColor(C(Paleta.FondoEncabezado));
        rango.Style.Border.SetBottomBorder(XLBorderStyleValues.Medium).Border.SetBottomBorderColor(C(Paleta.Tinta));
        rango.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);
        rango.Worksheet.Row(rango.FirstRow().RowNumber()).Height = 22;
    }

    // Celda con el código del alcance en blanco sobre su color (como la marca del PDF).
    private static void Insignia(IXLCell celda, string texto, string colorFondo)
    {
        celda.Value = texto;
        celda.Style.Fill.SetBackgroundColor(C(colorFondo));
        celda.Style.Font.SetBold().Font.SetFontColor(C("#FFFFFF"));
        celda.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
    }

    private static void Impresion(IXLWorksheet hoja, InformeInventario informe, bool horizontal)
    {
        var p = hoja.PageSetup;
        p.PaperSize = XLPaperSize.A4Paper;
        p.PageOrientation = horizontal ? XLPageOrientation.Landscape : XLPageOrientation.Portrait;
        p.FitToPages(1, 0); // todo el ancho en una página; el alto, las que hagan falta
        p.Margins.SetLeft(0.4).SetRight(0.4).SetTop(0.5).SetBottom(0.6);
        p.Footer.Left.AddText($"Inventario de emisiones {informe.Anio} · {informe.Organizacion}");
        p.Footer.Right.AddText("Página ");
        p.Footer.Right.AddText(XLHFPredefinedText.PageNumber);
        p.Footer.Right.AddText(" de ");
        p.Footer.Right.AddText(XLHFPredefinedText.NumberOfPages);
    }
}
