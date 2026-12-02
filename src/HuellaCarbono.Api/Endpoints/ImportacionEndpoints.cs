using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Importacion;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

// Formato "csv" (por defecto): el texto en Contenido. Formato "xlsx": el archivo en ContenidoBase64.
public sealed record DatosImportacion(string? Archivo, string? Contenido, bool Confirmar,
    string? Formato = null, string? ContenidoBase64 = null);

// Importación de registros de actividad desde un CSV o un Excel (.xlsx), en dos pasos:
//   confirmar = false → valida y devuelve el informe (filas, errores por fila y columna, resumen). No guarda nada.
//   confirmar = true  → si no hay ningún error, crea todos los registros en una transacción (todo o nada),
//                       agrupados en un lote_importacion; cada registro queda en el historial.
public static class ImportacionEndpoints
{
    // ~2 MB de texto o de .xlsx: de sobra para MaximoFilas filas.
    private const int LargoMaximoContenido = 2_000_000;
    private const string TipoXlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const int MaximoErroresDevueltos = 1000;

    public static void MapImportacion(this RouteGroupBuilder api)
    {
        api.MapPost("/periodos/{id:long}/importar", Importar).RequireAuthorization("Escritura");
        api.MapGet("/periodos/{id:long}/importar/plantilla", Plantilla).RequireAuthorization("Escritura");
    }

    private static async Task<IResult> Importar(long id, DatosImportacion d, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        var esExcel = string.Equals(d.Formato, "xlsx", StringComparison.OrdinalIgnoreCase);
        if (!esExcel && d.Formato is not null && !string.Equals(d.Formato, "csv", StringComparison.OrdinalIgnoreCase))
            return Resp.Error(400, "formato_invalido", "El formato debe ser csv o xlsx.");

        // Bytes del archivo: se usan para detectar si ya se importó.
        byte[] bytes;
        if (esExcel)
        {
            if (string.IsNullOrWhiteSpace(d.ContenidoBase64))
                return Resp.Error(400, "datos_invalidos", "El archivo está vacío.");
            if (d.ContenidoBase64.Length > LargoMaximoContenido / 3 * 4 + 4)
                return Resp.Error(400, "archivo_grande", "El archivo supera los 2 MB. Divídelo en varios archivos.");
            try { bytes = Convert.FromBase64String(d.ContenidoBase64); }
            catch (FormatException) { return Resp.Error(400, "archivo_invalido", "El archivo no llegó completo. Vuelve a cargarlo."); }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(d.Contenido))
                return Resp.Error(400, "datos_invalidos", "El archivo está vacío.");
            if (d.Contenido.Length > LargoMaximoContenido)
                return Resp.Error(400, "archivo_grande", "El archivo supera los 2 MB. Divídelo en varios archivos.");
            bytes = Encoding.UTF8.GetBytes(d.Contenido);
        }
        var archivo = string.IsNullOrWhiteSpace(d.Archivo) ? "importacion.csv" : d.Archivo.Trim();
        if (archivo.Length > 200) archivo = archivo[..200];

        int anio;
        await using (var cmd = ds.Comando("select anio, bloqueado from periodo_reporte where id = @id and organizacion_id = @org",
            ("id", id), ("org", u.OrganizacionId)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return Resp.Error(404, "no_existe", "El período no existe.");
            if (r.GetBoolean(1)) return Resp.Error(409, "periodo_bloqueado", "El período está cerrado y no admite registros nuevos.");
            anio = r.GetInt16(0);
        }

        var contexto = new ContextoImportacion(anio,
            await InstalacionesAsync(ds, u.OrganizacionId),
            await CategoriasAsync(ds),
            await ServicioCalculo.CargarFactoresAsync(ds, u.OrganizacionId));
        List<FilaArchivo> filas;
        try
        {
            filas = esExcel ? LectorExcel.Leer(bytes) : LectorCsv.LeerConNumero(d.Contenido!);
        }
        catch (ArchivoInvalidoException ex)
        {
            return Resp.Error(400, "archivo_invalido", ex.Message);
        }
        var resultado = ValidadorImportacion.Validar(filas, contexto);

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        // Facturas ya registradas en la organización (en cualquier período): error en su fila.
        var errores = resultado.Errores.ToList();
        var validas = resultado.Validas.ToList();
        var existentes = await ServicioRegistros.BuscarDocumentosAsync(conn, tx, u.OrganizacionId,
            validas.Where(v => v.Documento is not null).Select(v => v.Documento!).ToList());
        foreach (var fila in validas.Where(v => v.Documento is not null).ToList())
        {
            if (!existentes.TryGetValue(fila.Documento!.ToLowerInvariant(), out var duplicado)) continue;
            errores.Add(new ErrorFila(fila.Fila, "documento", ServicioRegistros.MensajeDocumentoDuplicado(duplicado)));
            validas.Remove(fila);
        }
        errores = errores.OrderBy(e => e.Fila).ToList();

        var informe = new
        {
            filas = resultado.Filas,
            validas = validas.Count,
            totalErrores = errores.Count,
            errores = errores.Take(MaximoErroresDevueltos)
                .Select(e => new { fila = e.Fila, columna = e.Columna, mensaje = e.Mensaje }),
            resumen = validas
                .GroupBy(v => (v.CategoriaId, v.Unidad))
                .Select(g => new
                {
                    categoria = contexto.Categorias.First(c => c.Id == g.Key.CategoriaId).Nombre,
                    unidad = g.Key.Unidad,
                    filas = g.Count(),
                    cantidad = g.Sum(v => v.Cantidad),
                })
                .OrderBy(x => x.categoria),
        };

        if (!d.Confirmar) return Results.Ok(informe);
        if (errores.Count > 0)
            return Results.Json(new
            {
                codigo = "errores_en_archivo",
                mensaje = errores.Count == 1
                    ? "El archivo tiene 1 error: corrígelo y vuelve a cargarlo. No se importó ningún registro."
                    : $"El archivo tiene {errores.Count} errores: corrígelos y vuelve a cargarlo. No se importó ningún registro.",
                informe.filas, informe.validas, informe.totalErrores, informe.errores, informe.resumen,
            }, statusCode: StatusCodes.Status422UnprocessableEntity);

        // El mismo archivo no se importa dos veces, salvo que ya no quede ningún registro de esa importación.
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        await using (var previo = conn.Comando(tx,
            "select l.id, l.creado_en, l.archivo, (select count(*) from registro_actividad r where r.lote_id = l.id) " +
            "from lote_importacion l where l.organizacion_id = @org and l.hash_archivo = @h for update",
            ("org", u.OrganizacionId), ("h", hash)))
        {
            await using var r = await previo.ExecuteReaderAsync();
            if (await r.ReadAsync())
            {
                var (loteId, fecha, nombre, quedan) = (r.GetInt64(0), r.GetFieldValue<DateTime>(1), r.GetString(2), r.GetInt64(3));
                await r.CloseAsync();
                if (quedan > 0)
                    return Resp.Error(409, "archivo_ya_importado",
                        $"Este archivo ya se importó el {fecha.ToLocalTime():dd/MM/yyyy HH:mm} como «{nombre}» ({quedan} registros siguen en el inventario).");
                await using var borrar = conn.Comando(tx, "delete from lote_importacion where id = @id", ("id", loteId));
                await borrar.ExecuteNonQueryAsync();
            }
        }

        long lote;
        try
        {
            await using (var crearLote = conn.Comando(tx,
                "insert into lote_importacion (organizacion_id, usuario_id, archivo, hash_archivo, filas_total, filas_error) " +
                "values (@org, @u, @a, @h, @t, 0) returning id",
                ("org", u.OrganizacionId), ("u", u.Id), ("a", archivo), ("h", hash), ("t", resultado.Filas)))
                lote = (long)(await crearLote.ExecuteScalarAsync())!;

            foreach (var f in validas)
            {
                await using var insertar = conn.Comando(tx,
                    "insert into registro_actividad " +
                    "(instalacion_id, periodo_id, categoria_id, lote_id, fecha_inicio, fecha_fin, cantidad, unidad, referencia_doc, creado_por) " +
                    "values (@i, @p, @c, @l, @fi, @ff, @q, @un, @d, @u)",
                    ("i", f.InstalacionId), ("p", id), ("c", (short)f.CategoriaId), ("l", lote), ("fi", f.FechaInicio),
                    ("ff", f.FechaFin), ("q", f.Cantidad), ("un", f.Unidad), ("d", f.Documento), ("u", u.Id));
                await insertar.ExecuteNonQueryAsync();
            }
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Resp.Error(409, "duplicado",
                "Otra persona importó o registró los mismos datos hace un momento. Vuelve a validar el archivo.");
        }

        // Cada registro queda en el historial con sus valores iniciales (incluido el lote), como al crearlo a mano.
        await using (var auditar = conn.Comando(tx,
            "insert into log_auditoria (usuario_id, entidad, entidad_id, accion, antes, despues) " +
            "select @u, 'registro_actividad', r.id, 'crear', null, to_jsonb(r) from registro_actividad r where r.lote_id = @l",
            ("u", u.Id), ("l", lote)))
            await auditar.ExecuteNonQueryAsync();

        await tx.CommitAsync();
        return Results.Created($"/api/v1/periodos/{id}/registros", new { loteId = lote, creados = validas.Count });
    }

    // Plantilla .xlsx del período con listas desplegables de las instalaciones y categorías de la organización.
    private static async Task<IResult> Plantilla(long id, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var org = user.Usuario().OrganizacionId;
        await using var cmd = ds.Comando("select anio from periodo_reporte where id = @id and organizacion_id = @org",
            ("id", id), ("org", org));
        if (await cmd.ExecuteScalarAsync() is not short anio) return Resp.Error(404, "no_existe", "El período no existe.");
        var xlsx = PlantillaExcel.Generar(anio, await InstalacionesAsync(ds, org), await CategoriasAsync(ds));
        return Results.File(xlsx, TipoXlsx, $"plantilla-registros-{anio}.xlsx");
    }

    private static async Task<List<InstalacionImportacion>> InstalacionesAsync(NpgsqlDataSource ds, long org)
    {
        await using var cmd = ds.Comando("select id, nombre, region from instalacion where organizacion_id = @org", ("org", org));
        await using var r = await cmd.ExecuteReaderAsync();
        var lista = new List<InstalacionImportacion>();
        while (await r.ReadAsync())
            lista.Add(new(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)));
        return lista;
    }

    private static async Task<List<CategoriaImportacion>> CategoriasAsync(NpgsqlDataSource ds)
    {
        await using var cmd = ds.Comando("select id, codigo, nombre from categoria_emision");
        await using var r = await cmd.ExecuteReaderAsync();
        var lista = new List<CategoriaImportacion>();
        while (await r.ReadAsync()) lista.Add(new(r.GetInt16(0), r.GetString(1), r.GetString(2)));
        return lista;
    }
}
