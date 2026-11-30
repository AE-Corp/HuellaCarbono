using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HuellaCarbono.Api.Exportacion;

// Informe PDF del período (A4 horizontal), diseño "cabecera oscura":
// - Primera página: banda oscura con el título, el total y una barra con el peso de cada alcance.
// - Tarjetas por alcance y tabla de registros agrupada por alcance, con subtotales y total final.
// - Cada alcance conserva su color en todo el informe (los mismos de la pantalla de Inventario).
// - Páginas siguientes: cabecera breve, encabezado de tabla repetido y pie con número de página.
// Medidas en puntos (1 pt = 4/3 px). QuestPDF se usa con su licencia Community
// (gratuita para organizaciones que facturan menos de 1 M USD al año).
public static class ExportadorPdf
{
    private const string Tinta = "#13201D";
    private const string TintaSuave = "#4A5B56";
    private const string Linea = "#BFCBC4";
    private const string LineaFila = "#DDE4E0";
    private const string FondoEncabezado = "#E6ECE9";
    private const string FondoTotal = "#DBE9E2";
    private const string Alerta = "#9A3524";
    private const string AlertaFondo = "#F3E1DC";
    private const string BandaEtiqueta = "#9FD3BF";
    private const string BandaSecundario = "#C9D4CF";
    private const float Margen = 30;

    // Texto (contraste suficiente sobre blanco y sobre su tinte), tinte de fondo y color sobre la banda oscura.
    private sealed record ColorAlcance(string Texto, string Tinte, string Banda);

    private static readonly IReadOnlyDictionary<string, ColorAlcance> Colores = new Dictionary<string, ColorAlcance>
    {
        ["1"] = new("#17594A", "#E1EEE9", "#3F9A7F"),
        ["2"] = new("#2B5F8F", "#E3EDF6", "#6FA6D6"),
        ["3"] = new("#7D5512", "#F5ECD9", "#D9A441"),
    };

    static ExportadorPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static byte[] Generar(InformeInventario informe)
    {
        var c = InformeInventario.Cultura;
        string T(decimal v) => v.ToString("#,##0.000", c);
        string Kg(decimal v) => v.ToString("#,##0.00", c);
        string Pct(decimal v) => v.ToString("0.0", c) + " %";
        var generado = informe.GeneradoEn.UtcDateTime.ToString(@"dd\/MM\/yyyy HH:mm", c);
        var estadoPeriodo = informe.Bloqueado ? "bloqueado" : "abierto";
        var pie = $"Inventario de emisiones {informe.Anio} · {informe.Organizacion}";

        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.A4.Landscape());
            p.Margin(0);
            p.PageColor(Colors.White);
            p.DefaultTextStyle(t => t.FontSize(9).FontColor(Tinta).LineHeight(1.3f));

            // Desde la segunda página: cabecera breve (la banda oscura va solo en la primera).
            p.Header().SkipOnce().PaddingHorizontal(Margen).PaddingTop(20).PaddingBottom(10).Row(r =>
            {
                r.RelativeItem().Text($"Inventario de emisiones {informe.Anio}").SemiBold();
                r.AutoItem().Text($"{informe.Organizacion} · continuación").FontColor(TintaSuave);
            });

            p.Content().Column(col =>
            {
                col.Item().ShowOnce().Element(e => Banda(e, informe, T(informe.TotalTCo2e), estadoPeriodo, generado));

                col.Item().PaddingHorizontal(Margen).PaddingTop(14).Column(cuerpo =>
                {
                    cuerpo.Spacing(10);

                    cuerpo.Item().ShowOnce().Row(fila =>
                    {
                        fila.Spacing(9);
                        foreach (var a in informe.PorAlcance)
                            fila.RelativeItem().Element(e => TarjetaAlcance(e, a, T(a.TCo2e),
                                Pct(informe.TotalTCo2e == 0 ? 0 : a.TCo2e / informe.TotalTCo2e * 100)));
                    });

                    if (informe.SinCalculo > 0)
                        cuerpo.Item().ShowOnce().Background(AlertaFondo).CornerRadius(3).PaddingVertical(6).PaddingHorizontal(9)
                            .Text($"{informe.SinCalculo} registro(s) sin cálculo vigente no suman en el total. " +
                                  "Recalcula el período para incluirlos.")
                            .FontColor(Alerta).Medium();

                    cuerpo.Item().ShowOnce().PaddingTop(2).Text("Registros de actividad").FontSize(12).SemiBold();

                    if (informe.Registros.Count == 0)
                    {
                        cuerpo.Item().Text("El período no tiene registros.").FontColor(TintaSuave);
                        return;
                    }

                    cuerpo.Item().Element(e => TablaRegistros(e, informe, Kg));
                });
            });

            p.Footer().PaddingHorizontal(Margen).PaddingBottom(16).PaddingTop(8)
                .BorderTop(0.75f).BorderColor(Linea).PaddingTop(6).Row(r =>
                {
                    r.RelativeItem().Text(pie).FontColor(TintaSuave).FontSize(8);
                    r.AutoItem().Text(t =>
                    {
                        t.DefaultTextStyle(s => s.FontColor(TintaSuave).FontSize(8));
                        t.Span("Página ");
                        t.CurrentPageNumber();
                        t.Span(" de ");
                        t.TotalPages();
                    });
                });
        })).GeneratePdf();
    }

    private static void Banda(IContainer e, InformeInventario informe, string total, string estadoPeriodo, string generado)
    {
        e.Background(Tinta).PaddingHorizontal(Margen).PaddingTop(20).PaddingBottom(16).Row(r =>
        {
            r.Spacing(24);
            r.RelativeItem().AlignBottom().Column(izq =>
            {
                izq.Spacing(4);
                izq.Item().Text($"INFORME DE HUELLA DE CARBONO · {informe.Organizacion.ToUpperInvariant()}")
                    .FontSize(9).SemiBold().LetterSpacing(0.08f).FontColor(BandaEtiqueta);
                izq.Item().Text($"Inventario de emisiones {informe.Anio}").FontSize(24).SemiBold().FontColor(Colors.White);
                izq.Item().Text($"Período {informe.Anio} {estadoPeriodo} · Generado el {generado} UTC").FontColor(BandaSecundario);
            });
            r.ConstantItem(285).AlignBottom().Column(der =>
            {
                der.Spacing(5);
                der.Item().Text("Total del período").Medium().FontColor(BandaSecundario);
                der.Item().Text(t =>
                {
                    t.Span(total).FontSize(31).Bold().FontColor(Colors.White);
                    t.Span("  t CO2e").FontSize(10.5f).FontColor(BandaSecundario);
                });
                der.Item().Height(7.5f).Element(barra => BarraAlcances(barra, informe));
            });
        });
    }

    // Una barra repartida según el peso de cada alcance. Sin emisiones calculadas: barra neutra.
    private static void BarraAlcances(IContainer e, InformeInventario informe)
    {
        var tramos = informe.PorAlcance.Where(a => a.TCo2e > 0).ToList();
        if (tramos.Count == 0)
        {
            e.Background(TintaSuave);
            return;
        }
        e.Row(r =>
        {
            r.Spacing(1.5f);
            foreach (var a in tramos)
                r.RelativeItem((float)a.TCo2e).Background(Colores[a.Alcance].Banda);
        });
    }

    private static void TarjetaAlcance(IContainer e, TotalAlcance a, string t, string porcentaje)
    {
        var color = Colores[a.Alcance];
        e.Background(color.Tinte).CornerRadius(4).PaddingVertical(8).PaddingHorizontal(10).Row(r =>
        {
            r.Spacing(9);
            r.ConstantItem(25).AlignMiddle().Height(25).Background(color.Texto).CornerRadius(4)
                .AlignCenter().AlignMiddle().Text($"A{a.Alcance}").FontSize(10.5f).Bold().FontColor(Colors.White);
            r.RelativeItem().AlignMiddle().Column(txt =>
            {
                txt.Item().Text(a.Nombre.Split(" · ").Last()).SemiBold();   // "A1" ya identifica el alcance
                txt.Item().Text($"{a.Registros} registros · {porcentaje}").FontColor(TintaSuave);
            });
            r.AutoItem().AlignMiddle().Column(cifra =>
            {
                cifra.Item().AlignRight().Text(t).FontSize(16.5f).SemiBold().FontColor(color.Texto);
                cifra.Item().AlignRight().Text("t CO2e").FontColor(TintaSuave);
            });
        });
    }

    private static void TablaRegistros(IContainer e, InformeInventario informe, Func<decimal, string> kg)
    {
        var c = InformeInventario.Cultura;
        string F(DateOnly d) => d.ToString(@"dd\/MM\/yyyy", c);   // "/" literal: es-CL usa "-" como separador

        e.Table(tabla =>
        {
            tabla.ColumnsDefinition(cd =>
            {
                cd.ConstantColumn(27);   // N.º
                cd.ConstantColumn(30);   // Alcance
                cd.RelativeColumn(1.7f); // Categoría
                cd.RelativeColumn();     // Instalación
                cd.ConstantColumn(64);   // Desde
                cd.ConstantColumn(64);   // Hasta
                cd.ConstantColumn(66);   // Cantidad
                cd.ConstantColumn(38);   // Unidad
                cd.ConstantColumn(69);   // Documento
                cd.ConstantColumn(58);   // Estado
                cd.ConstantColumn(84);   // kg CO2e
            });

            // QuestPDF repite este encabezado en cada página.
            tabla.Header(h =>
            {
                string[] titulos = ["N.º", "Alc.", "Categoría", "Instalación", "Desde", "Hasta", "Cantidad", "Unidad", "Documento", "Estado", "kg CO2e"];
                for (var i = 0; i < titulos.Length; i++)
                {
                    var celda = h.Cell().Background(FondoEncabezado).BorderBottom(1.5f).BorderColor(Tinta)
                        .PaddingVertical(5).PaddingHorizontal(4);
                    (i is 6 or 10 ? celda.AlignRight() : celda).Text(titulos[i]).SemiBold();
                }
            });

            foreach (var grupo in informe.PorAlcance.Where(a => a.Registros > 0))
            {
                var color = Colores[grupo.Alcance];
                foreach (var r in informe.Registros.Where(r => r.Alcance == grupo.Alcance))
                {
                    Celda(tabla.Cell()).Text(r.Id.ToString(c)).FontColor(TintaSuave);
                    Celda(tabla.Cell()).AlignLeft().Width(15).Height(13).Background(color.Texto).CornerRadius(2)
                        .AlignCenter().AlignMiddle().Text(r.Alcance).Bold().FontColor(Colors.White);
                    Celda(tabla.Cell()).Text(r.Categoria).ClampLines(1);
                    Celda(tabla.Cell()).Text(r.Instalacion).ClampLines(1);
                    Celda(tabla.Cell()).Text(F(r.FechaInicio)).ClampLines(1);
                    Celda(tabla.Cell()).Text(F(r.FechaFin)).ClampLines(1);
                    Celda(tabla.Cell()).AlignRight().Text(r.Cantidad.ToString("#,##0.###", c));
                    Celda(tabla.Cell()).Text(r.Unidad);
                    Celda(tabla.Cell()).Text(r.ReferenciaDoc ?? "—").ClampLines(1);
                    Celda(tabla.Cell()).Text(InformeInventario.NombreEstado(r.Estado)).FontColor(TintaSuave);
                    if (r.KgCo2e is { } valor)
                        Celda(tabla.Cell()).AlignRight().Text(kg(valor)).Medium();
                    else
                        Celda(tabla.Cell()).AlignRight().Background(Alerta).CornerRadius(6).PaddingHorizontal(6)
                            .Text("Sin cálculo").SemiBold().FontColor(Colors.White);
                }

                tabla.Cell().ColumnSpan(9).Element(x => Subtotal(x, color))
                    .Text($"Subtotal {grupo.Nombre}").SemiBold().FontColor(color.Texto);
                tabla.Cell().ColumnSpan(2).Element(x => Subtotal(x, color)).AlignRight()
                    .Text($"{kg(grupo.TCo2e * 1000)} kg").Bold().FontColor(color.Texto);
            }

            tabla.Cell().ColumnSpan(9).Element(Total).Text("Total del período").SemiBold();
            tabla.Cell().ColumnSpan(2).Element(Total).AlignRight().Text($"{kg(informe.TotalTCo2e * 1000)} kg CO2e").Bold();
        });
    }

    private static IContainer Celda(IContainer celda) =>
        celda.BorderBottom(0.75f).BorderColor(LineaFila).PaddingVertical(3.5f).PaddingHorizontal(4).AlignMiddle();

    private static IContainer Subtotal(IContainer celda, ColorAlcance color) =>
        celda.Background(color.Tinte).BorderBottom(0.75f).BorderColor(Linea).PaddingVertical(4).PaddingHorizontal(4);

    private static IContainer Total(IContainer celda) =>
        celda.Background(FondoTotal).BorderTop(1.5f).BorderColor(Tinta).PaddingVertical(5).PaddingHorizontal(4);
}
