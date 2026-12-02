using ClosedXML.Excel;
using HuellaCarbono.Api.Exportacion;

namespace HuellaCarbono.Api.Importacion;

// Plantilla .xlsx para importar registros de un período. La hoja «Registros» trae la cabecera y validación de
// datos: listas desplegables de instalaciones, categorías y unidades de la organización, fechas dentro del año
// y cantidad mayor que cero. Así Excel evita la mayoría de los errores antes de cargar el archivo.
// No trae filas de ejemplo (se importarían por descuido): los ejemplos están en «Instrucciones».
public static class PlantillaExcel
{
    private const int FilasConValidacion = ValidadorImportacion.MaximoFilas + 1;

    private static readonly string[] Unidades = ["l", "gal", "m3", "kwh", "mwh", "gj", "mmbtu", "km", "mi", "kg", "t", "lb", "usd"];

    public static byte[] Generar(int anio, IReadOnlyList<InstalacionImportacion> instalaciones,
        IReadOnlyList<CategoriaImportacion> categorias)
    {
        using var libro = new XLWorkbook();
        libro.Style.Font.FontName = "Calibri";
        libro.Style.Font.FontSize = 11;

        var registros = libro.AddWorksheet("Registros");
        var instrucciones = libro.AddWorksheet("Instrucciones");
        var listas = libro.AddWorksheet("Listas");

        // --- Listas (origen de los desplegables) ---
        listas.Cell(1, 1).Value = "Instalaciones";
        listas.Cell(1, 2).Value = "Código de categoría";
        listas.Cell(1, 3).Value = "Categoría";
        listas.Cell(1, 4).Value = "Unidades";
        var nombres = instalaciones.Select(i => i.Nombre).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        for (var i = 0; i < nombres.Count; i++) listas.Cell(i + 2, 1).Value = nombres[i];
        for (var i = 0; i < categorias.Count; i++)
        {
            listas.Cell(i + 2, 2).Value = categorias[i].Codigo;
            listas.Cell(i + 2, 3).Value = categorias[i].Nombre;
        }
        for (var i = 0; i < Unidades.Length; i++) listas.Cell(i + 2, 4).Value = Unidades[i];
        Encabezado(listas.Range(1, 1, 1, 4));
        listas.Columns(1, 4).AdjustToContents();

        // --- Registros ---
        for (var i = 0; i < ValidadorImportacion.Columnas.Length; i++)
            registros.Cell(1, i + 1).Value = ValidadorImportacion.Columnas[i];
        Encabezado(registros.Range(1, 1, 1, ValidadorImportacion.Columnas.Length));
        registros.SheetView.FreezeRows(1);
        double[] anchos = [28, 22, 14, 14, 14, 10, 20];
        for (var i = 0; i < anchos.Length; i++) registros.Column(i + 1).Width = anchos[i];

        var ultima = FilasConValidacion;
        registros.Range(2, 3, ultima, 4).Style.DateFormat.Format = "dd/mm/yyyy";
        registros.Range(2, 5, ultima, 5).Style.NumberFormat.Format = "#,##0.####";
        registros.Range(2, 7, ultima, 7).Style.NumberFormat.Format = "@"; // la factura como texto (conserva ceros a la izquierda)

        if (nombres.Count > 0)
            Lista(registros.Range(2, 1, ultima, 1), listas.Range(2, 1, nombres.Count + 1, 1),
                "Instalación", "Elige una instalación de la lista (se administran en Instalaciones).");
        Lista(registros.Range(2, 2, ultima, 2), listas.Range(2, 2, categorias.Count + 1, 2),
            "Categoría", "Elige el código de categoría de la lista. Los nombres están en la hoja Listas.");
        Lista(registros.Range(2, 6, ultima, 6), listas.Range(2, 4, Unidades.Length + 1, 4),
            "Unidad", "Elige la unidad de la lista.");

        var desde = new DateTime(anio, 1, 1);
        var hasta = new DateTime(anio, 12, 31);
        var fechaInicio = registros.Range(2, 3, ultima, 3).CreateDataValidation();
        fechaInicio.Date.Between(desde, hasta);
        Mensajes(fechaInicio, "Fecha de inicio", $"Una fecha de {anio}, el año del período (dd/mm/aaaa).");
        var fechaFin = registros.Range(2, 4, ultima, 4).CreateDataValidation();
        fechaFin.Date.GreaterThan(desde.AddDays(-1));
        Mensajes(fechaFin, "Fecha de término", "Igual o posterior a la fecha de inicio (dd/mm/aaaa).");
        var cantidad = registros.Range(2, 5, ultima, 5).CreateDataValidation();
        cantidad.Decimal.GreaterThan(0);
        Mensajes(cantidad, "Cantidad", "Un número mayor que cero, en la unidad de la columna «unidad».");

        // --- Instrucciones ---
        instrucciones.Column(1).Width = 18;
        instrucciones.Column(2).Width = 90;
        instrucciones.Cell(1, 1).Value = $"Importar registros de actividad · período {anio}";
        instrucciones.Cell(1, 1).Style.Font.Bold = true;
        instrucciones.Cell(1, 1).Style.Font.FontSize = 14;
        instrucciones.Cell(2, 1).Value =
            "Completa la hoja «Registros», una fila por registro, y cárgala en Inventario → Importar. " +
            "Si alguna fila tiene un error no se importa ninguna; la app indica la fila y la columna.";
        instrucciones.Range(2, 1, 2, 2).Merge().Style.Alignment.WrapText = true;
        instrucciones.Row(2).Height = 32;

        (string Columna, string Descripcion, string Ejemplo)[] ayuda =
        [
            ("instalacion", "Nombre de la instalación, de la lista.", nombres.FirstOrDefault() ?? "Planta Santiago"),
            ("categoria", "Código de la categoría, de la lista (los nombres están en la hoja Listas).", "S2_ELEC"),
            ("fecha_inicio", $"Inicio del período facturado. Debe ser de {anio}.", $"01/03/{anio}"),
            ("fecha_fin", "Término del período facturado.", $"31/03/{anio}"),
            ("cantidad", "Cantidad consumida, mayor que cero.", "12500,5"),
            ("unidad", "Unidad de la cantidad. Debe existir un factor de emisión en esa unidad o convertible a ella.", "kwh"),
            ("documento", "Opcional. Número de factura; cada factura se registra una sola vez.", "FAC-0001"),
        ];
        instrucciones.Cell(4, 1).Value = "Columna";
        instrucciones.Cell(4, 2).Value = "Qué va · ejemplo";
        Encabezado(instrucciones.Range(4, 1, 4, 2));
        for (var i = 0; i < ayuda.Length; i++)
        {
            instrucciones.Cell(5 + i, 1).Value = ayuda[i].Columna;
            instrucciones.Cell(5 + i, 2).Value = $"{ayuda[i].Descripcion}  Ejemplo: {ayuda[i].Ejemplo}";
            instrucciones.Cell(5 + i, 2).Style.Alignment.WrapText = true;
        }

        registros.SetTabActive();
        using var salida = new MemoryStream();
        libro.SaveAs(salida);
        return salida.ToArray();
    }

    private static void Encabezado(IXLRange rango)
    {
        rango.Style.Font.Bold = true;
        rango.Style.Font.FontColor = XLColor.White;
        rango.Style.Fill.BackgroundColor = XLColor.FromHtml(Paleta.Tinta);
    }

    private static void Lista(IXLRange destino, IXLRange origen, string titulo, string mensaje)
    {
        var v = destino.CreateDataValidation();
        v.List(origen, true);
        Mensajes(v, titulo, mensaje);
    }

    private static void Mensajes(IXLDataValidation v, string titulo, string mensaje)
    {
        v.IgnoreBlanks = true;
        v.InputTitle = titulo;
        v.InputMessage = mensaje;
        v.ShowInputMessage = true;
        v.ErrorTitle = titulo;
        v.ErrorMessage = mensaje;
        v.ShowErrorMessage = true;
        v.ErrorStyle = XLErrorStyle.Stop;
    }
}
