using System.Globalization;
using ClosedXML.Excel;

namespace HuellaCarbono.Api.Importacion;

public sealed class ArchivoInvalidoException(string mensaje) : Exception(mensaje);

// Lee la hoja de registros de un .xlsx como filas de texto, para validarlas igual que un CSV.
// Las celdas con tipo de Excel se convierten sin ambigüedad: fechas a aaaa-mm-dd y números con coma decimal
// y sin separador de miles (1.234 en Excel es uno coma dos tres cuatro, nunca mil doscientos).
// Las fórmulas aportan su último valor calculado. Los números de fila son los de Excel.
public static class LectorExcel
{
    public static List<FilaArchivo> Leer(byte[] bytes)
    {
        // Un .xlsx es un ZIP: empieza con "PK". Un .xls antiguo (binario) o un CSV renombrado no.
        if (bytes.Length < 4 || bytes[0] != 'P' || bytes[1] != 'K')
            throw new ArchivoInvalidoException(
                "El archivo no es un Excel .xlsx. Si es un .xls antiguo, ábrelo en Excel y guárdalo como .xlsx o como CSV.");

        XLWorkbook libro;
        try
        {
            libro = new XLWorkbook(new MemoryStream(bytes));
        }
        catch (Exception)
        {
            throw new ArchivoInvalidoException("No se pudo leer el Excel. Revisa que no esté dañado ni protegido con contraseña.");
        }

        using (libro)
        {
            // La hoja «Registros» (la de la plantilla) o, si no existe, la primera visible.
            var visibles = libro.Worksheets.Where(h => h.Visibility == XLWorksheetVisibility.Visible).ToList();
            var hoja = visibles.FirstOrDefault(h => h.Name.Trim().Equals("Registros", StringComparison.OrdinalIgnoreCase))
                ?? visibles.FirstOrDefault();
            var rango = hoja?.RangeUsed();
            if (hoja is null || rango is null) return [];

            int primera = rango.FirstColumn().ColumnNumber(), ultima = rango.LastColumn().ColumnNumber();
            var filas = new List<FilaArchivo>();
            foreach (var fila in hoja.RowsUsed())
            {
                var celdas = Enumerable.Range(primera, ultima - primera + 1).Select(c => Texto(fila.Cell(c))).ToArray();
                if (celdas.Any(c => c.Trim().Length > 0)) filas.Add(new FilaArchivo(fila.RowNumber(), celdas));
            }
            return filas;
        }
    }

    // El valor que Excel guardó al calcular la fórmula; si el archivo no lo trae (lo generó otro programa),
    // se calcula aquí. Una fórmula que no se puede calcular queda vacía y el validador lo informa.
    private static XLCellValue ValorDeFormula(IXLCell celda)
    {
        if (!celda.CachedValue.IsBlank) return celda.CachedValue;
        try { return celda.Value; }
        catch (Exception) { return Blank.Value; }
    }

    private static string Texto(IXLCell celda)
    {
        var v = celda.HasFormula ? ValorDeFormula(celda) : celda.Value;
        return v.Type switch
        {
            XLDataType.Text => v.GetText(),
            XLDataType.Number => v.GetNumber().ToString("0.###############", CultureInfo.InvariantCulture).Replace('.', ','),
            XLDataType.DateTime => v.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            XLDataType.Boolean => v.GetBoolean() ? "VERDADERO" : "FALSO",
            XLDataType.TimeSpan => v.GetTimeSpan().ToString(),
            XLDataType.Error => "#ERROR",
            _ => "",
        };
    }
}
