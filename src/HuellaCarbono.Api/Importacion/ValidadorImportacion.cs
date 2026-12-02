using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HuellaCarbono.Motor;

namespace HuellaCarbono.Api.Importacion;

public sealed record InstalacionImportacion(long Id, string Nombre, string? Region);
public sealed record CategoriaImportacion(int Id, string Codigo, string Nombre);

// Lo que se necesita para validar un archivo sin tocar la base: año del período, instalaciones y categorías
// de la organización, y los factores que puede usar (catálogo común + propios).
public sealed record ContextoImportacion(
    int AnioPeriodo,
    IReadOnlyList<InstalacionImportacion> Instalaciones,
    IReadOnlyList<CategoriaImportacion> Categorias,
    IReadOnlyList<Factor> Factores);

public sealed record FilaImportada(int Fila, long InstalacionId, int CategoriaId, DateOnly FechaInicio, DateOnly FechaFin,
    decimal Cantidad, string Unidad, string? Documento);

// Errores del archivo completo (cabecera, tamaño) van en la fila de la cabecera. Columna null = la fila entera.
public sealed record ErrorFila(int Fila, string? Columna, string Mensaje);

public sealed record ResultadoValidacion(int Filas, IReadOnlyList<FilaImportada> Validas, IReadOnlyList<ErrorFila> Errores);

// Valida un CSV de registros de actividad con las mismas reglas que el formulario: instalación y categoría
// existentes, fechas coherentes dentro del año del período, cantidad positiva, unidad con factor aplicable
// (categoría, región de la instalación y fecha) y factura no repetida en el archivo.
// La factura repetida contra la base la revisa quien llama (necesita la base).
public static partial class ValidadorImportacion
{
    public const int MaximoFilas = 2000;
    private static readonly CultureInfo Chile = CultureInfo.GetCultureInfo("es-CL");

    public static readonly string[] Columnas = ["instalacion", "categoria", "fecha_inicio", "fecha_fin", "cantidad", "unidad", "documento"];
    private static readonly string[] Obligatorias = ["instalacion", "categoria", "fecha_inicio", "fecha_fin", "cantidad", "unidad"];

    // Otros nombres de cabecera aceptados (ya normalizados: minúsculas, sin tildes, espacios como _).
    private static readonly Dictionary<string, string> AliasColumnas = new()
    {
        ["inicio"] = "fecha_inicio", ["desde"] = "fecha_inicio", ["fecha_desde"] = "fecha_inicio",
        ["fin"] = "fecha_fin", ["hasta"] = "fecha_fin", ["fecha_hasta"] = "fecha_fin", ["fecha_termino"] = "fecha_fin",
        ["factura"] = "documento", ["n_factura"] = "documento", ["referencia_doc"] = "documento", ["referencia"] = "documento",
    };

    // Nombres de unidad aceptados → unidad que entiende el motor.
    private static readonly Dictionary<string, string> AliasUnidades = new()
    {
        ["l"] = "l", ["lt"] = "l", ["lts"] = "l", ["litro"] = "l", ["litros"] = "l",
        ["gal"] = "gal", ["galon"] = "gal", ["galones"] = "gal",
        ["m3"] = "m3", ["m³"] = "m3",
        ["kwh"] = "kwh", ["mwh"] = "mwh", ["gj"] = "gj", ["mmbtu"] = "mmbtu",
        ["km"] = "km", ["mi"] = "mi", ["milla"] = "mi", ["millas"] = "mi",
        ["kg"] = "kg", ["t"] = "t", ["ton"] = "t", ["tonelada"] = "t", ["toneladas"] = "t", ["lb"] = "lb",
        ["usd"] = "usd", ["us$"] = "usd",
    };

    private static readonly string[] FormatosFecha =
        ["yyyy-MM-dd", "d/M/yyyy", "d-M-yyyy", "d.M.yyyy", "d/M/yy", "d-M-yy"];

    public static ResultadoValidacion Validar(string contenidoCsv, ContextoImportacion ctx) =>
        Validar(LectorCsv.LeerConNumero(contenidoCsv), ctx);

    // Filas de un CSV o de un Excel; la primera no vacía es la cabecera.
    public static ResultadoValidacion Validar(IReadOnlyList<FilaArchivo> filas, ContextoImportacion ctx)
    {
        var filaCabecera = filas.Count > 0 ? filas[0].Numero : 1;
        if (filas.Count <= 1)
            return new(0, [], [new(filaCabecera, null, "El archivo no tiene filas de datos: debajo de la cabecera va un registro por fila.")]);
        if (filas.Count - 1 > MaximoFilas)
            return new(filas.Count - 1, [], [new(filaCabecera, null, string.Format(Chile,
                "El archivo tiene {0:N0} filas y el máximo es {1:N0} por importación. Divídelo en varios archivos.",
                filas.Count - 1, MaximoFilas))]);

        // Posición de cada columna conocida según la cabecera.
        var indice = new Dictionary<string, int>();
        var cabecera = filas[0].Celdas;
        for (var i = 0; i < cabecera.Length; i++)
        {
            var nombre = Normalizar(cabecera[i]).Replace(' ', '_').Replace('-', '_');
            nombre = AliasColumnas.GetValueOrDefault(nombre, nombre);
            if (Columnas.Contains(nombre)) indice.TryAdd(nombre, i);
        }
        var faltan = Obligatorias.Where(c => !indice.ContainsKey(c)).ToList();
        if (faltan.Count > 0)
            return new(filas.Count - 1, [], [new(filaCabecera, null,
                $"Faltan columnas en la cabecera: {string.Join(", ", faltan)}. Descarga la plantilla para ver el formato.")]);

        var instalaciones = ctx.Instalaciones.ToDictionary(i => Normalizar(i.Nombre));
        var categorias = new Dictionary<string, CategoriaImportacion>();
        foreach (var c in ctx.Categorias)
        {
            categorias.TryAdd(Normalizar(c.Codigo), c);
            categorias.TryAdd(Normalizar(c.Nombre), c);
        }

        var validas = new List<FilaImportada>();
        var errores = new List<ErrorFila>();
        var documentos = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var (numero, celdas) in filas.Skip(1))
        {
            var erroresFila = new List<ErrorFila>();
            string Celda(string columna) =>
                indice.TryGetValue(columna, out var i) && i < celdas.Length ? celdas[i].Trim() : "";
            void Error(string columna, string mensaje) => erroresFila.Add(new(numero, columna, mensaje));
            string? Obligatoria(string columna)
            {
                var v = Celda(columna);
                if (v.Length > 0) return v;
                Error(columna, $"La columna «{columna}» es obligatoria.");
                return null;
            }

            InstalacionImportacion? instalacion = null;
            if (Obligatoria("instalacion") is { } nombreInstalacion
                && !instalaciones.TryGetValue(Normalizar(nombreInstalacion), out instalacion))
                Error("instalacion", $"La instalación «{nombreInstalacion}» no existe. Revisa el nombre en Instalaciones.");

            CategoriaImportacion? categoria = null;
            if (Obligatoria("categoria") is { } textoCategoria
                && !categorias.TryGetValue(Normalizar(textoCategoria), out categoria))
                Error("categoria", $"La categoría «{textoCategoria}» no existe. Usa el código (p. ej. S2_ELEC) o el nombre exacto.");

            DateOnly? inicio = null, fin = null;
            if (Obligatoria("fecha_inicio") is { } textoInicio)
            {
                inicio = LeerFecha(textoInicio);
                if (inicio is null) Error("fecha_inicio", $"«{textoInicio}» no es una fecha válida. Usa dd/mm/aaaa, por ejemplo 01/03/{ctx.AnioPeriodo}.");
                else if (inicio.Value.Year != ctx.AnioPeriodo)
                {
                    Error("fecha_inicio", $"La fecha de inicio debe estar en {ctx.AnioPeriodo}, el año del período.");
                    inicio = null;
                }
            }
            if (Obligatoria("fecha_fin") is { } textoFin)
            {
                fin = LeerFecha(textoFin);
                if (fin is null) Error("fecha_fin", $"«{textoFin}» no es una fecha válida. Usa dd/mm/aaaa, por ejemplo 31/03/{ctx.AnioPeriodo}.");
                else if (inicio is { } i && fin < i) Error("fecha_fin", "La fecha de término no puede ser anterior a la de inicio.");
            }

            decimal? cantidad = null;
            if (Obligatoria("cantidad") is { } textoCantidad)
            {
                var (valor, error) = LeerCantidad(textoCantidad);
                if (error is not null) Error("cantidad", error);
                else if (valor <= 0) Error("cantidad", "La cantidad debe ser mayor que cero.");
                else if (valor >= 100_000_000_000_000m) Error("cantidad", "La cantidad es demasiado grande.");
                else cantidad = valor;
            }

            string? unidad = null;
            if (Obligatoria("unidad") is { } textoUnidad)
            {
                if (!AliasUnidades.TryGetValue(Normalizar(textoUnidad).Replace(" ", ""), out unidad))
                    Error("unidad", $"La unidad «{textoUnidad}» no se reconoce. Usa, por ejemplo: l, gal, m3, kwh, km, kg, t o usd.");
                // Solo se puede comprobar el factor si la instalación, la categoría y la fecha son válidas.
                else if (instalacion is not null && categoria is not null && inicio is not null)
                {
                    var aplicables = MotorCalculo.UnidadesAplicables(ctx.Factores, categoria.Id, inicio.Value, instalacion.Region);
                    if (aplicables.Motivo is { } motivo)
                        Error("unidad", motivo switch
                        {
                            MotivoSinFactor.Region => $"No hay factor de «{categoria.Nombre}» para la región {instalacion.Region ?? "(sin región)"} de la instalación «{instalacion.Nombre}». Agrega un factor propio para esa región.",
                            MotivoSinFactor.Fecha => $"Ningún factor de «{categoria.Nombre}» está vigente al {inicio.Value:dd/MM/yyyy}.",
                            _ => $"La categoría «{categoria.Nombre}» no tiene factores de emisión.",
                        });
                    else if (!aplicables.Unidades.Contains(unidad))
                        Error("unidad", $"«{textoUnidad}» no sirve para «{categoria.Nombre}» en esa región y fecha. Usa: {string.Join(", ", aplicables.Unidades)}.");
                }
            }

            var documento = ServicioRegistros.NormalizarDocumento(Celda("documento"));
            if (documento is { Length: > ServicioRegistros.LargoMaximoDocumento })
                Error("documento", $"El número de factura no puede superar los {ServicioRegistros.LargoMaximoDocumento} caracteres.");
            else if (documento is not null && !documentos.TryAdd(documento, numero))
                Error("documento", $"La factura «{documento}» se repite en la fila {documentos[documento]} del archivo. Cada factura va una sola vez.");

            if (erroresFila.Count > 0) errores.AddRange(erroresFila);
            else validas.Add(new(numero, instalacion!.Id, categoria!.Id, inicio!.Value, fin!.Value, cantidad!.Value, unidad!, documento));
        }

        return new(filas.Count - 1, validas, errores);
    }

    private static DateOnly? LeerFecha(string texto) =>
        DateOnly.TryParseExact(texto, FormatosFecha, CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ? f : null;

    // Acepta coma o punto decimal y separador de miles. Si hay los dos, el último es el decimal.
    // Un solo punto seguido de exactamente tres cifras (1.500) es ambiguo y se rechaza: en Chile suele
    // ser separador de miles, pero en un CSV en inglés es decimal.
    private static (decimal Valor, string? Error) LeerCantidad(string texto)
    {
        var t = texto.Replace(" ", "").Replace(" ", "");
        int puntos = t.Count(c => c == '.'), comas = t.Count(c => c == ',');
        if (puntos > 0 && comas > 0)
            t = t.LastIndexOf(',') > t.LastIndexOf('.') ? t.Replace(".", "").Replace(',', '.') : t.Replace(",", "");
        else if (comas == 1) t = t.Replace(',', '.');
        else if (comas > 1) return (0, $"«{texto}» no es un número válido. Escríbelo sin separador de miles, por ejemplo 1234,5.");
        else if (puntos > 1) t = t.Replace(".", "");
        else if (puntos == 1 && MilesAmbiguos().IsMatch(t))
            return (0, $"«{texto}» es ambiguo: ¿miles o decimales? Escríbelo sin separador de miles ({t.Replace(".", "")}) o con coma decimal ({t.Replace('.', ',')}).");

        return decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
            ? (v, null)
            : (0, $"«{texto}» no es un número válido.");
    }

    [GeneratedRegex(@"^-?\d{1,3}\.\d{3}$")]
    private static partial Regex MilesAmbiguos();

    // Minúsculas, sin tildes y con espacios simples, para comparar nombres escritos a mano.
    private static string Normalizar(string texto)
    {
        var sinTildes = new StringBuilder();
        foreach (var c in texto.Trim().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sinTildes.Append(c);
        return MultiplesEspacios().Replace(sinTildes.ToString().ToLowerInvariant(), " ");
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiplesEspacios();
}
