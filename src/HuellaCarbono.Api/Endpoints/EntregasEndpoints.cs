using System.Security.Claims;
using System.Text;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Facturas;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

// Panel de entregas (MAPA-facturas-automaticas.md, módulo panel-entregas): todo lo que llegó por las conexiones,
// qué pasó con cada factura y, para lo «por asignar», qué regla falta. Solo administradores.
public static class EntregasEndpoints
{
    public const int TamanoPorDefecto = 25;
    public const int TamanoMaximo = 100;

    // Filtros de la lista. Cada uno elige entregas (archivos); los de documento valen si algún DTE del archivo cumple.
    public static readonly IReadOnlyDictionary<string, string> Filtros = new Dictionary<string, string>
    {
        ["por_resolver"] = "(e.estado = 'rechazada' or exists (select 1 from entrega_documento x where x.entrega_id = e.id and x.estado in ('por_asignar', 'rechazado')))",
        ["en_cola"] = Documento("pendiente"),
        ["procesado"] = Documento("procesado"),
        ["por_asignar"] = Documento("por_asignar"),
        ["rechazado"] = Documento("rechazado"),
        ["reemplazado"] = Documento("reemplazado"),
        ["sin_leer"] = "e.estado = 'sin_leer'",
        ["archivo_rechazado"] = "e.estado = 'rechazada'",
    };

    private static string Documento(string estado) =>
        $"exists (select 1 from entrega_documento x where x.entrega_id = e.id and x.estado = '{estado}')";

    public static void MapEntregas(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/entregas").RequireAuthorization("Admin");
        g.MapGet("", Listar);
        g.MapGet("/{id:long}/archivo", Descargar);
        g.MapGet("/{id:long}/diagnostico", Diagnosticar);
    }

    private sealed record Fila(long Id, long ConexionId, string Conexion, string Archivo, string TipoContenido, int Tamano,
        string Estado, JsonElement Errores, DateTime RecibidaEn);

    private static async Task<IResult> Listar(ClaimsPrincipal user, NpgsqlDataSource ds,
        long? conexion, string? estado, string? buscar, int? pagina, int? tamano)
    {
        var org = user.Usuario().OrganizacionId;
        estado = string.IsNullOrWhiteSpace(estado) ? null : estado.Trim();
        if (estado is not null && !Filtros.ContainsKey(estado))
            return Resp.Error(400, "filtro_invalido", $"Estado desconocido. Usa uno de: {string.Join(", ", Filtros.Keys)}.");
        var p = Math.Max(1, pagina ?? 1);
        var t = Math.Clamp(tamano ?? TamanoPorDefecto, 1, TamanoMaximo);

        // Condiciones comunes (organización, conexión y texto): el resumen las usa sin el filtro de estado.
        var parametros = new List<(string, object?)> { ("o", org) };
        var baseSql = new StringBuilder("e.organizacion_id = @o");
        if (conexion is { } c)
        {
            baseSql.Append(" and e.conexion_id = @c");
            parametros.Add(("c", c));
        }
        if (!string.IsNullOrWhiteSpace(buscar))
        {
            baseSql.Append(" and (e.archivo ilike @b escape '\\' or exists (select 1 from entrega_documento y " +
                "where y.entrega_id = e.id and (y.clave ilike @b escape '\\' or y.folio::text = @f)))");
            var texto = buscar.Trim();
            parametros.Add(("b", "%" + texto.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%"));
            parametros.Add(("f", texto));
        }
        var donde = estado is null ? baseSql.ToString() : $"{baseSql} and {Filtros[estado]}";

        var resumen = new Dictionary<string, long>();
        var columnas = string.Join(", ", Filtros.Select(f => $"count(*) filter (where {f.Value})"));
        await using (var cmd = ds.Comando($"select count(*), {columnas} from entrega e where {baseSql}", [.. parametros]))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            await r.ReadAsync();
            resumen["todas"] = r.GetInt64(0);
            var i = 1;
            foreach (var nombre in Filtros.Keys) resumen[nombre] = r.GetInt64(i++);
        }

        long total;
        await using (var cmd = ds.Comando($"select count(*) from entrega e where {donde}", [.. parametros]))
            total = (long)(await cmd.ExecuteScalarAsync())!;

        var filas = new List<Fila>();
        await using (var cmd = ds.Comando(
            "select e.id, e.conexion_id, c.nombre, e.archivo, e.tipo_contenido, e.tamano, e.estado, e.errores::text, e.recibida_en " +
            $"from entrega e join conexion c on c.id = e.conexion_id where {donde} " +
            "order by e.recibida_en desc, e.id desc limit @limite offset @desde",
            [.. parametros, ("limite", t), ("desde", (p - 1) * t)]))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                filas.Add(new Fila(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt32(5),
                    r.GetString(6), JsonDocument.Parse(r.GetString(7)).RootElement, r.GetFieldValue<DateTime>(8)));
        }

        var documentos = new Dictionary<long, List<object>>();
        if (filas.Count > 0)
        {
            await using var cmd = ds.Comando("""
                select d.id, d.entrega_id, d.indice, d.clave, d.rut_emisor, d.tipo_dte, d.folio, d.fecha_emision, d.estado,
                       d.motivos::text, d.resultado, d.procesado_en,
                       coalesce(array_agg(r.id order by r.id) filter (where r.id is not null), '{}')
                from entrega_documento d left join registro_actividad r on r.entrega_documento_id = d.id
                where d.entrega_id = any(@ids)
                group by d.id order by d.entrega_id, d.indice
                """, ("ids", filas.Select(f => f.Id).ToArray()));
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                var entregaId = r.GetInt64(1);
                if (!documentos.TryGetValue(entregaId, out var lista)) documentos[entregaId] = lista = [];
                lista.Add(new
                {
                    id = r.GetInt64(0),
                    indice = r.GetInt32(2),
                    clave = r.GetString(3),
                    rutEmisor = r.GetString(4),
                    tipoDte = r.GetInt16(5),
                    folio = r.GetInt64(6),
                    fechaEmision = r.GetFieldValue<DateOnly>(7),
                    estado = r.GetString(8),
                    motivos = JsonSerializer.Deserialize<List<MotivoPendiente>>(r.GetString(9), JsonSerializerOptions.Web),
                    resultado = r.IsDBNull(10) ? null : r.GetString(10),
                    procesadoEn = r.IsDBNull(11) ? (DateTime?)null : r.GetFieldValue<DateTime>(11),
                    registros = r.GetFieldValue<long[]>(12),
                });
            }
        }

        return Results.Ok(new
        {
            total,
            pagina = p,
            tamano = t,
            resumen,
            entregas = filas.Select(f => new
            {
                id = f.Id,
                conexionId = f.ConexionId,
                conexion = f.Conexion,
                archivo = f.Archivo,
                tipoContenido = f.TipoContenido,
                tamano = f.Tamano,
                estado = f.Estado,
                errores = f.Errores,
                recibidaEn = f.RecibidaEn,
                documentos = documentos.GetValueOrDefault(f.Id) ?? [],
            }),
        });
    }

    // El archivo tal como llegó. Siempre como descarga: un archivo recibido nunca se abre dentro de la aplicación.
    private static async Task<IResult> Descargar(long id, ClaimsPrincipal user, NpgsqlDataSource ds, HttpContext http)
    {
        await using var cmd = ds.Comando(
            "select archivo, tipo_contenido, contenido from entrega where id = @id and organizacion_id = @o",
            ("id", id), ("o", user.Usuario().OrganizacionId));
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return NoExiste();
        http.Response.Headers.XContentTypeOptions = "nosniff";
        http.Response.Headers.CacheControl = "private, no-store";
        return Results.File(r.GetFieldValue<byte[]>(2), r.GetString(1), fileDownloadName: r.GetString(0));
    }

    // Aplica las reglas actuales al archivo recibido, sin guardar nada: muestra qué registros saldrían o qué falta.
    private static async Task<IResult> Diagnosticar(long id, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var org = user.Usuario().OrganizacionId;
        string estado;
        byte[] contenido;
        await using (var cmd = ds.Comando("select estado, contenido from entrega where id = @id and organizacion_id = @o",
            ("id", id), ("o", org)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return NoExiste();
            (estado, contenido) = (r.GetString(0), r.GetFieldValue<byte[]>(1));
        }
        if (estado == EstadosEntrega.SinLeer)
            return Resp.Error(409, "sin_leer", "Este archivo se guardó, pero Huella todavía no lee este formato (por ahora solo XML de DTE).");
        return Results.Ok(await ReglasEndpoints.ProbarAsync(ds, org, contenido));
    }

    private static IResult NoExiste() => Resp.Error(404, "no_existe", "La entrega no existe.");
}
