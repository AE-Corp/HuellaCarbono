using System.Text;
using HuellaCarbono.Api.Endpoints;

namespace HuellaCarbono.Api;

// Evidencias adjuntas a un registro: qué archivos se aceptan y cómo se nombran.
public static class ReglasEvidencia
{
    public const int TamanoMaximo = 10 * 1024 * 1024;
    public const int MaximoPorRegistro = 20;
    public const int LargoMaximoNombre = 150;

    // El tipo se decide por el contenido, no por la extensión ni por lo que diga el navegador. Solo formatos de
    // respaldo habituales: PDF, imágenes de mapa de bits (no SVG: puede llevar scripts) y XML (DTE).
    public static string? Tipo(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 5 && b[..5].SequenceEqual("%PDF-"u8)) return "application/pdf";
        if (OrganizacionEndpoints.TipoImagen(b) is { } imagen) return imagen;
        return EsXml(b) ? "application/xml" : null;
    }

    // Un XML empieza (tras un BOM UTF-8 y espacios opcionales) con "<?xml" o con una etiqueta.
    private static bool EsXml(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) b = b[3..];
        var i = 0;
        while (i < b.Length && b[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') i++;
        if (i + 1 >= b.Length || b[i] != '<') return false;
        var siguiente = b[i + 1];
        var pareceXml = b[(i + 1)..].StartsWith("?xml"u8)
            || siguiente is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z';
        // SVG y HTML también son marcado, pero no son respaldo y pueden llevar scripts.
        return pareceXml && !ContieneEtiqueta(b, "<svg") && !ContieneEtiqueta(b, "<html") && !ContieneEtiqueta(b, "<!doctype html");
    }

    // Busca la etiqueta (sin distinguir mayúsculas) en los primeros 4 KB, donde está el elemento raíz.
    private static bool ContieneEtiqueta(ReadOnlySpan<byte> b, string etiqueta)
    {
        var inicio = Encoding.ASCII.GetString(b[..Math.Min(b.Length, 4096)]);
        return inicio.Contains(etiqueta, StringComparison.OrdinalIgnoreCase);
    }

    public static string Extension(string tipo) => tipo switch
    {
        "application/pdf" => ".pdf",
        "image/png" => ".png",
        "image/jpeg" => ".jpg",
        "image/webp" => ".webp",
        _ => ".xml",
    };

    // Nombre para mostrar y para descargar: sin carpetas ni caracteres de control, acotado, y con la extensión
    // del tipo real (un «factura.pdf» que en realidad es una imagen se descarga como «factura.png»).
    public static string Nombre(string? original, string tipo)
    {
        var nombre = Path.GetFileName((original ?? "").Replace('\\', '/'));
        var limpio = new StringBuilder();
        foreach (var c in nombre.Normalize(NormalizationForm.FormC))
            if (!char.IsControl(c) && c is not ('"' or '/' or ':' or '*' or '?' or '<' or '>' or '|')) limpio.Append(c);
        var baseNombre = Path.GetFileNameWithoutExtension(limpio.ToString()).Trim().TrimEnd('.');
        if (baseNombre.Length == 0) baseNombre = "evidencia";
        var extension = Extension(tipo);
        if (baseNombre.Length > LargoMaximoNombre - extension.Length)
            baseNombre = baseNombre[..(LargoMaximoNombre - extension.Length)];
        return baseNombre + extension;
    }
}
