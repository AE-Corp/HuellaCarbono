namespace HuellaCarbono.Api.Facturas;

// Resultado de leer un archivo con uno o varios DTE. Un error con Indice pertenece a ese documento (que no
// aparece en Documentos); sin Indice, es del archivo completo.
public sealed record ResultadoLecturaDte(IReadOnlyList<DocumentoDte> Documentos, IReadOnlyList<ErrorDte> Errores);

public sealed record ErrorDte(string Codigo, string Mensaje, int? Indice = null, string? Campo = null);

public sealed record DocumentoDte(
    int Indice,                                    // posición del DTE dentro del archivo, desde 0
    int Tipo, string NombreTipo, long Folio,
    DateOnly FechaEmision, DateOnly? FechaVencimiento, DateOnly? PeriodoDesde, DateOnly? PeriodoHasta,
    ParteDte Emisor, ParteDte Receptor,
    TotalesDte Totales,
    IReadOnlyList<ItemDte> Items,
    IReadOnlyList<ReferenciaDte> Referencias)
{
    // Identidad del documento ante el SII: el mismo emisor no repite tipo y folio.
    public string Clave => $"{Emisor.Rut}/{Tipo}/{Folio}";
    public bool EsNotaDeCredito => Tipo is 61 or 112;
    public bool EsNotaDeDebito => Tipo is 56 or 111;
}

public sealed record ParteDte(string Rut, string? RazonSocial, string? Giro = null,
    string? CodigoInterno = null, string? Direccion = null, string? Comuna = null);

public sealed record TotalesDte(decimal? Neto, decimal? Exento, decimal? Iva, decimal Total);

// Unidad: la del motor (kwh, l, m3…) o null si no se reconoce; UnidadOriginal conserva el texto del XML.
public sealed record ItemDte(int Linea, string Nombre, string? Descripcion,
    decimal? Cantidad, string? UnidadOriginal, string? Unidad,
    decimal? PrecioUnitario, decimal Monto, IReadOnlyList<CodigoItem> Codigos);

public sealed record CodigoItem(string Tipo, string Valor);

// CodigoReferencia (CodRef del SII): 1 anula el documento, 2 corrige texto, 3 corrige montos.
public sealed record ReferenciaDte(int Linea, string TipoDocumento, string? Folio, DateOnly? Fecha,
    int? CodigoReferencia, string? Razon);

public static class TiposDte
{
    private static readonly Dictionary<int, string> Nombres = new()
    {
        [29] = "Factura de inicio",
        [30] = "Factura",
        [32] = "Factura de venta exenta",
        [33] = "Factura electrónica",
        [34] = "Factura no afecta o exenta electrónica",
        [35] = "Boleta",
        [38] = "Boleta exenta",
        [39] = "Boleta electrónica",
        [41] = "Boleta exenta electrónica",
        [43] = "Liquidación factura electrónica",
        [46] = "Factura de compra electrónica",
        [52] = "Guía de despacho electrónica",
        [56] = "Nota de débito electrónica",
        [61] = "Nota de crédito electrónica",
        [110] = "Factura de exportación electrónica",
        [111] = "Nota de débito de exportación electrónica",
        [112] = "Nota de crédito de exportación electrónica",
    };

    public static bool Existe(int tipo) => Nombres.ContainsKey(tipo);

    public static string Nombre(int tipo) => Nombres.GetValueOrDefault(tipo, $"Documento tipo {tipo}");
}
