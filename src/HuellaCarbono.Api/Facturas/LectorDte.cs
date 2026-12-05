using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using HuellaCarbono.Api.Importacion;

namespace HuellaCarbono.Api.Facturas;

// Lee el XML de un Documento Tributario Electrónico del SII (Chile): un DTE suelto, un EnvioDTE o un
// EnvioBOLETA, con o sin namespace. Biblioteca pura: no usa red, disco ni base de datos, y devuelve los
// problemas como errores (nunca lanza excepciones por el contenido del archivo). Spec: SPEC-lector-dte.md
public static class LectorDte
{
    public const int TamanoMaximo = 2_000_000;
    public const int DocumentosMaximos = 500;

    static LectorDte()
    {
        // Además de UTF-8 e ISO-8859-1 (las del SII), algunos sistemas declaran windows-1252.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    private static readonly string[] Raices = ["DTE", "EnvioDTE", "EnvioBOLETA"];
    // Contenedor de los datos dentro de <DTE>: documento normal, exportación o liquidación.
    private static readonly string[] Contenedores = ["Documento", "Exportaciones", "Liquidacion"];

    public static ResultadoLecturaDte Leer(ReadOnlySpan<byte> xml)
    {
        if (xml.IsEmpty) return ErrorArchivo("archivo_vacio", "El archivo está vacío.");
        if (xml.Length > TamanoMaximo)
            return ErrorArchivo("archivo_grande", "El archivo supera los 2 MB. Envía los documentos en varios archivos.");
        if (xml.StartsWith("%PDF"u8))
            return ErrorArchivo("no_es_xml", "El archivo es un PDF. Por ahora solo se leen facturas electrónicas en XML.");

        XDocument doc;
        try
        {
            using var lector = XmlReader.Create(new MemoryStream(xml.ToArray(), writable: false), Opciones);
            doc = XDocument.Load(lector, LoadOptions.None);
        }
        catch (XmlException) when (TieneDtd(xml))
        {
            return ErrorArchivo("xml_no_permitido",
                "El XML declara un DTD o entidades, que no se aceptan por seguridad. Envía el XML tal como lo genera el SII.");
        }
        catch (Exception ex) when (ex is XmlException or ArgumentException or DecoderFallbackException or NotSupportedException)
        {
            return ErrorArchivo("no_es_xml", "El archivo no es un XML válido o está incompleto.");
        }

        var raiz = doc.Root!;
        if (!Raices.Contains(raiz.Name.LocalName))
            return ErrorArchivo("no_es_dte",
                $"El XML no es una factura electrónica del SII (se esperaba DTE, EnvioDTE o EnvioBOLETA y llegó «{raiz.Name.LocalName}»).");

        var dtes = raiz.Name.LocalName == "DTE"
            ? [raiz]
            : raiz.Elements().Where(e => e.Name.LocalName == "SetDTE").Elements().Where(e => e.Name.LocalName == "DTE").ToList();
        if (dtes.Count == 0)
            return ErrorArchivo("no_es_dte", "El envío no contiene ningún DTE.");
        if (dtes.Count > DocumentosMaximos)
            return ErrorArchivo("demasiados_documentos",
                $"El envío trae {dtes.Count:N0} documentos y el máximo es {DocumentosMaximos:N0}. Divídelo en varios envíos.");

        var documentos = new List<DocumentoDte>();
        var errores = new List<ErrorDte>();
        for (var i = 0; i < dtes.Count; i++)
        {
            var (documento, erroresDoc) = LeerDocumento(dtes[i], i);
            if (documento is not null) documentos.Add(documento);
            errores.AddRange(erroresDoc);
        }
        return new ResultadoLecturaDte(documentos, errores);
    }

    private static readonly XmlReaderSettings Opciones = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,      // defensa contra XXE y «billion laughs»
        XmlResolver = null,
        MaxCharactersFromEntities = 1024,
        MaxCharactersInDocument = 4L * TamanoMaximo,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        IgnoreWhitespace = true,
    };

    // Un DOCTYPE en UTF-8/ASCII/Latin-1 o en UTF-16: se informa como "no permitido" en vez de "no es XML".
    private static bool TieneDtd(ReadOnlySpan<byte> xml) =>
        xml.IndexOf("<!DOCTYPE"u8) >= 0 || xml.IndexOf("<\0!\0D\0O\0C\0T\0Y\0P\0E\0"u8) >= 0;

    private static ResultadoLecturaDte ErrorArchivo(string codigo, string mensaje) => new([], [new ErrorDte(codigo, mensaje)]);

    private static (DocumentoDte?, List<ErrorDte>) LeerDocumento(XElement dte, int indice)
    {
        var errores = new List<ErrorDte>();
        void Error(string codigo, string campo, string mensaje) => errores.Add(new ErrorDte(codigo, mensaje, indice, campo));

        var documento = dte.Elements().FirstOrDefault(e => Contenedores.Contains(e.Name.LocalName));
        if (documento is null)
        {
            Error("campo_faltante", "Documento", "El DTE no trae el bloque «Documento» con los datos de la factura.");
            return (null, errores);
        }

        var encabezado = Hijo(documento, "Encabezado");
        var idDoc = Hijo(encabezado, "IdDoc");
        var emisor = Hijo(encabezado, "Emisor");
        var receptor = Hijo(encabezado, "Receptor");
        var totales = Hijo(encabezado, "Totales");

        // Campos obligatorios y con formato: cada problema se informa con el nombre del campo del SII.
        string? Obligatorio(XElement? padre, string campo)
        {
            var valor = Texto(padre, campo);
            if (valor is null) Error("campo_faltante", campo, $"Falta el campo «{campo}».");
            return valor;
        }
        DateOnly? Fecha(XElement? padre, string campo, bool obligatorio)
        {
            var texto = obligatorio ? Obligatorio(padre, campo) : Texto(padre, campo);
            if (texto is null) return null;
            if (DateOnly.TryParseExact(texto, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)) return f;
            Error("campo_invalido", campo, $"«{texto}» no es una fecha válida en «{campo}» (formato AAAA-MM-DD).");
            return null;
        }
        decimal? Numero(XElement? padre, string campo, bool obligatorio)
        {
            var texto = obligatorio ? Obligatorio(padre, campo) : Texto(padre, campo);
            if (texto is null) return null;
            if (decimal.TryParse(texto, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture, out var n)) return n;
            Error("campo_invalido", campo, $"«{texto}» no es un número válido en «{campo}».");
            return null;
        }
        string? RutDe(XElement? padre, string campo, bool obligatorio)
        {
            var texto = obligatorio ? Obligatorio(padre, campo) : Texto(padre, campo);
            if (texto is null) return null;
            var rut = Rut.Normalizar(texto);
            if (rut is null) Error("rut_invalido", campo, $"El RUT «{texto}» de «{campo}» no es válido (dígito verificador incorrecto).");
            return rut;
        }

        int tipo = 0;
        if (Obligatorio(idDoc, "TipoDTE") is { } textoTipo && !int.TryParse(textoTipo, NumberStyles.None, CultureInfo.InvariantCulture, out tipo))
            Error("campo_invalido", "TipoDTE", $"«{textoTipo}» no es un tipo de documento válido.");
        long folio = 0;
        if (Obligatorio(idDoc, "Folio") is { } textoFolio
            && (!long.TryParse(textoFolio, NumberStyles.None, CultureInfo.InvariantCulture, out folio) || folio <= 0))
            Error("campo_invalido", "Folio", $"«{textoFolio}» no es un folio válido.");
        var emision = Fecha(idDoc, "FchEmis", true);
        var vencimiento = Fecha(idDoc, "FchVenc", false);
        var desde = Fecha(idDoc, "PeriodoDesde", false);
        var hasta = Fecha(idDoc, "PeriodoHasta", false);

        var rutEmisor = RutDe(emisor, "RUTEmisor", true);
        var razonEmisor = Texto(emisor, "RznSoc") ?? Texto(emisor, "RznSocEmisor");
        if (razonEmisor is null && emisor is not null) Error("campo_faltante", "RznSoc", "Falta la razón social del emisor («RznSoc»).");
        var rutReceptor = RutDe(receptor, "RUTRecep", true);
        var total = Numero(totales, "MntTotal", true);
        var neto = Numero(totales, "MntNeto", false);
        var exento = Numero(totales, "MntExe", false);
        var iva = Numero(totales, "IVA", false);

        var items = new List<ItemDte>();
        foreach (var detalle in documento.Elements().Where(e => e.Name.LocalName == "Detalle"))
        {
            var linea = Numero(detalle, "NroLinDet", true);
            var nombre = Obligatorio(detalle, "NmbItem");
            var monto = Numero(detalle, "MontoItem", true);
            var cantidad = Numero(detalle, "QtyItem", false);
            var precio = Numero(detalle, "PrcItem", false);
            var unidadOriginal = Texto(detalle, "UnmdItem");
            var codigos = detalle.Elements().Where(e => e.Name.LocalName == "CdgItem")
                .Select(c => (Tipo: Texto(c, "TpoCodigo"), Valor: Texto(c, "VlrCodigo")))
                .Where(c => c.Valor is not null)
                .Select(c => new CodigoItem(c.Tipo ?? "", c.Valor!))
                .ToList();
            if (linea is { } l && nombre is not null && monto is { } m)
                items.Add(new ItemDte((int)Math.Clamp(l, 0, int.MaxValue), nombre, Texto(detalle, "DscItem"), cantidad,
                    unidadOriginal, Unidades.Normalizar(unidadOriginal), precio, m, codigos));
        }

        var referencias = new List<ReferenciaDte>();
        foreach (var referencia in documento.Elements().Where(e => e.Name.LocalName == "Referencia"))
        {
            var linea = Numero(referencia, "NroLinRef", false);
            var codRef = Texto(referencia, "CodRef");
            referencias.Add(new ReferenciaDte(
                linea is { } l ? (int)Math.Clamp(l, 0, int.MaxValue) : referencias.Count + 1,
                Texto(referencia, "TpoDocRef") ?? "",
                Texto(referencia, "FolioRef"),
                Fecha(referencia, "FchRef", false),
                int.TryParse(codRef, NumberStyles.None, CultureInfo.InvariantCulture, out var c) ? c : null,
                Texto(referencia, "RazonRef")));
        }

        if (errores.Count > 0) return (null, errores);

        return (new DocumentoDte(
            indice, tipo, TiposDte.Nombre(tipo), folio,
            emision!.Value, vencimiento, desde, hasta,
            new ParteDte(rutEmisor!, razonEmisor, Texto(emisor, "GiroEmis") ?? Texto(emisor, "GiroEmisor")),
            new ParteDte(rutReceptor!, Texto(receptor, "RznSocRecep"), Texto(receptor, "GiroRecep"),
                Texto(receptor, "CdgIntRecep"), Texto(receptor, "DirRecep"), Texto(receptor, "CmnaRecep")),
            new TotalesDte(neto, exento, iva, total!.Value),
            items, referencias), errores);
    }

    private static XElement? Hijo(XElement? padre, string nombre) =>
        padre?.Elements().FirstOrDefault(e => e.Name.LocalName == nombre);

    // Texto recortado del hijo, o null si no está o está vacío.
    private static string? Texto(XElement? padre, string nombre) =>
        Hijo(padre, nombre)?.Value.Trim() is { Length: > 0 } v ? v : null;
}
