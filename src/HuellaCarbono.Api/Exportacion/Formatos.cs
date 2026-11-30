namespace HuellaCarbono.Api.Exportacion;

public enum FormatoExportacion { Xlsx, Pdf }

public static class Formatos
{
    public static bool TryParse(string? texto, out FormatoExportacion formato)
    {
        switch (texto?.Trim().ToLowerInvariant())
        {
            case "xlsx": formato = FormatoExportacion.Xlsx; return true;
            case "pdf": formato = FormatoExportacion.Pdf; return true;
            default: formato = default; return false;
        }
    }

    public static string TipoContenido(FormatoExportacion f) => f switch
    {
        FormatoExportacion.Pdf => "application/pdf",
        _ => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    };

    public static string NombreArchivo(InformeInventario informe, FormatoExportacion f) =>
        $"inventario-emisiones-{informe.Anio}.{(f == FormatoExportacion.Pdf ? "pdf" : "xlsx")}";

    public static byte[] Generar(InformeInventario informe, FormatoExportacion f) => f switch
    {
        FormatoExportacion.Pdf => ExportadorPdf.Generar(informe),
        _ => ExportadorExcel.Generar(informe),
    };
}
