using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HuellaCarbono.Api.Exportacion;

// Informe PDF del período: encabezado, resumen por alcance y tabla de registros (A4 horizontal).
// QuestPDF se usa con su licencia Community (gratuita para organizaciones que facturan menos de 1 M USD al año).
public static class ExportadorPdf
{
    private const string Tinta = "#14221E";
    private const string TintaSuave = "#55645F";
    private const string Linea = "#D5DDD9";
    private const string Fondo = "#E6ECE9";

    static ExportadorPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static byte[] Generar(InformeInventario informe)
    {
        var c = InformeInventario.Cultura;
        string T(decimal v) => v.ToString("#,##0.000", c);
        string Kg(decimal v) => v.ToString("#,##0.00", c);
        string Cant(decimal v) => v.ToString("#,##0.###", c);
        string F(DateOnly d) => d.ToString(@"dd\/MM\/yyyy", c);   // "/" literal: es-CL usa "-" como separador

        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.A4.Landscape());
            p.Margin(32);
            p.DefaultTextStyle(t => t.FontSize(9).FontColor(Tinta));

            p.Header().PaddingBottom(12).Column(col =>
            {
                col.Item().Text($"Inventario de emisiones {informe.Anio}").FontSize(18).SemiBold();
                col.Item().Text(t =>
                {
                    t.Span(informe.Organizacion).SemiBold();
                    t.Span(informe.Bloqueado ? " · Período bloqueado" : "").FontColor(TintaSuave);
                    t.Span($" · Generado el {informe.GeneradoEn.UtcDateTime.ToString(@"dd\/MM\/yyyy HH:mm", c)} UTC")
                        .FontColor(TintaSuave);
                });
            });

            p.Content().Column(col =>
            {
                col.Spacing(14);

                // Resumen
                col.Item().Row(row =>
                {
                    row.ConstantItem(200).Column(total =>
                    {
                        total.Item().Text("Total del período").FontColor(TintaSuave);
                        total.Item().Text(t =>
                        {
                            t.Span(T(informe.TotalTCo2e)).FontSize(22).SemiBold();
                            t.Span(" t CO2e").FontColor(TintaSuave);
                        });
                    });
                    row.RelativeItem().Table(tabla =>
                    {
                        tabla.ColumnsDefinition(cd => { cd.RelativeColumn(3); cd.RelativeColumn(); cd.RelativeColumn(); });
                        tabla.Header(h =>
                        {
                            Encabezado(h.Cell(), "Alcance");
                            Encabezado(h.Cell(), "Registros", derecha: true);
                            Encabezado(h.Cell(), "t CO2e", derecha: true);
                        });
                        foreach (var a in informe.PorAlcance)
                        {
                            Celda(tabla.Cell(), a.Nombre);
                            Celda(tabla.Cell(), a.Registros.ToString(c), derecha: true);
                            Celda(tabla.Cell(), T(a.TCo2e), derecha: true);
                        }
                    });
                });

                if (informe.SinCalculo > 0)
                    col.Item().Text(
                        $"{informe.SinCalculo} registro(s) sin cálculo vigente no suman en el total. Recalcula el período para incluirlos.")
                        .Italic().FontColor(TintaSuave);

                // Registros
                col.Item().Text("Registros de actividad").FontSize(12).SemiBold();
                if (informe.Registros.Count == 0)
                {
                    col.Item().Text("El período no tiene registros.").FontColor(TintaSuave);
                    return;
                }
                col.Item().Table(tabla =>
                {
                    tabla.ColumnsDefinition(cd =>
                    {
                        cd.ConstantColumn(36);   // N.º
                        cd.ConstantColumn(28);   // Alcance
                        cd.RelativeColumn(3);    // Categoría
                        cd.RelativeColumn(2);    // Instalación
                        cd.ConstantColumn(58);   // Desde
                        cd.ConstantColumn(58);   // Hasta
                        cd.RelativeColumn(1.3f); // Cantidad
                        cd.ConstantColumn(44);   // Unidad
                        cd.RelativeColumn(1.5f); // Documento
                        cd.ConstantColumn(56);   // Estado
                        cd.RelativeColumn(1.5f); // kg CO2e
                    });
                    tabla.Header(h =>
                    {
                        Encabezado(h.Cell(), "N.º");
                        Encabezado(h.Cell(), "Alc.");
                        Encabezado(h.Cell(), "Categoría");
                        Encabezado(h.Cell(), "Instalación");
                        Encabezado(h.Cell(), "Desde");
                        Encabezado(h.Cell(), "Hasta");
                        Encabezado(h.Cell(), "Cantidad", derecha: true);
                        Encabezado(h.Cell(), "Unidad");
                        Encabezado(h.Cell(), "Documento");
                        Encabezado(h.Cell(), "Estado");
                        Encabezado(h.Cell(), "kg CO2e", derecha: true);
                    });
                    foreach (var r in informe.Registros)
                    {
                        Celda(tabla.Cell(), r.Id.ToString(c));
                        Celda(tabla.Cell(), r.Alcance);
                        Celda(tabla.Cell(), r.Categoria);
                        Celda(tabla.Cell(), r.Instalacion);
                        Celda(tabla.Cell(), F(r.FechaInicio));
                        Celda(tabla.Cell(), F(r.FechaFin));
                        Celda(tabla.Cell(), Cant(r.Cantidad), derecha: true);
                        Celda(tabla.Cell(), r.Unidad);
                        Celda(tabla.Cell(), r.ReferenciaDoc ?? "—");
                        Celda(tabla.Cell(), InformeInventario.NombreEstado(r.Estado));
                        Celda(tabla.Cell(), r.KgCo2e is { } kg ? Kg(kg) : "Sin cálculo", derecha: true);
                    }
                });
            });

            p.Footer().AlignRight().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontColor(TintaSuave).FontSize(8));
                t.Span("Página ");
                t.CurrentPageNumber();
                t.Span(" de ");
                t.TotalPages();
            });
        })).GeneratePdf();
    }

    private static void Encabezado(IContainer celda, string texto, bool derecha = false)
    {
        var c = celda.Background(Fondo).BorderBottom(1).BorderColor(Linea).PaddingVertical(4).PaddingHorizontal(4);
        (derecha ? c.AlignRight() : c).Text(texto).SemiBold();
    }

    private static void Celda(IContainer celda, string texto, bool derecha = false)
    {
        var c = celda.BorderBottom(0.5f).BorderColor(Linea).PaddingVertical(3).PaddingHorizontal(4);
        (derecha ? c.AlignRight() : c).Text(texto);
    }
}
