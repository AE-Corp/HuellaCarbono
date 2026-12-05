using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Facturas;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

public sealed record ResultadoSolicitud(string? Estado, string? Mensaje);

// Respuesta de las rutas de solicitudes (admin y herramienta).
public sealed record Solicitud(long Id, string Estado, DateTime SolicitadaEn, string SolicitadaPor,
    DateTime? TomadaEn, DateTime? TerminadaEn, string? Mensaje);

// Botón «Sincronizar»: el admin deja una solicitud y la herramienta, que consulta cada pocos segundos, la toma,
// envía lo pendiente, informa el inventario y avisa cómo terminó. Huella nunca se conecta a la fuente.
// Spec: SPEC-estado-conexiones.md
public static class SincronizacionEndpoints
{
    // Si la herramienta tomó la solicitud y no avisó el resultado en este plazo, se da por vencida.
    public static readonly TimeSpan PlazoEnCurso = TimeSpan.FromMinutes(10);
    public const int LargoMensaje = 500;

    private const string Columnas =
        "s.id, s.estado, s.solicitada_en, u.nombre, s.tomada_en, s.terminada_en, s.mensaje " +
        "from solicitud_sincronizacion s join usuario u on u.id = s.solicitada_por";

    // Bajo /api/v1/conexiones (política Admin).
    public static void MapSolicitudesAdmin(this RouteGroupBuilder conexiones) =>
        conexiones.MapPost("/{id:long}/sincronizar", Solicitar);

    // Bajo /entrada (solo llave).
    public static void MapSolicitudesEntrada(this RouteGroupBuilder entrada)
    {
        entrada.MapPost("/solicitud/tomar", Tomar);
        entrada.MapPost("/solicitud/{id:long}/terminar", Terminar);
    }

    private static async Task<IResult> Solicitar(long id, ClaimsPrincipal user, NpgsqlDataSource ds, ServicioLectura lectura)
    {
        var u = user.Usuario();
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var cmd = conn.Comando(tx,
            "select activa from conexion where id = @id and organizacion_id = @o for update", ("id", id), ("o", u.OrganizacionId)))
        {
            var activa = await cmd.ExecuteScalarAsync();
            if (activa is null) return Resp.Error(404, "no_existe", "La conexión no existe.");
            if (!(bool)activa) return Resp.Error(409, "conexion_revocada", "La conexión está revocada: crea una nueva.");
        }
        await VencerAsync(conn, tx, id);

        // Si ya hay una abierta, se devuelve esa: apretar dos veces no encola dos sincronizaciones.
        var abierta = await LeerAsync(conn, tx, "s.conexion_id = @c and s.estado in ('pendiente', 'en_curso')", id);
        if (abierta is not null) return Results.Ok(abierta);

        long nueva;
        await using (var cmd = conn.Comando(tx,
            "insert into solicitud_sincronizacion (organizacion_id, conexion_id, solicitada_por) values (@o, @c, @u) returning id",
            ("o", u.OrganizacionId), ("c", id), ("u", u.Id)))
            nueva = (long)(await cmd.ExecuteScalarAsync())!;
        await Db.AuditarAsync(conn, tx, u.Id, "conexion", id, "sincronizar", null,
            JsonSerializer.Serialize(new { solicitud = nueva }));
        var solicitud = (await LeerAsync(conn, tx, "s.id = @c", nueva))!;
        await tx.CommitAsync();
        lectura.Despertar();   // si es de lectura, Huella la toma de inmediato; si es de envío, no hace nada
        return Results.Json(solicitud, statusCode: StatusCodes.Status201Created);
    }

    // La herramienta pregunta si hay algo que hacer: toma la solicitud pendiente (200) o no hay nada (204).
    private static async Task<IResult> Tomar(ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var conexionId = ConexionDe(user);
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await VencerAsync(conn, tx, conexionId);

        long? tomada;
        await using (var cmd = conn.Comando(tx,
            "update solicitud_sincronizacion set estado = 'en_curso', tomada_en = now() " +
            "where id = (select id from solicitud_sincronizacion where conexion_id = @c and estado = 'pendiente' " +
            "            order by id limit 1 for update skip locked) returning id", ("c", conexionId)))
            tomada = (long?)await cmd.ExecuteScalarAsync();
        if (tomada is null)
        {
            await tx.CommitAsync();
            return Results.NoContent();
        }
        var solicitud = await LeerAsync(conn, tx, "s.id = @c", tomada.Value);
        await tx.CommitAsync();
        return Results.Ok(solicitud);
    }

    private static async Task<IResult> Terminar(long id, ResultadoSolicitud? r, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        if (r?.Estado is not ("completada" or "fallida"))
            return Resp.Error(400, "datos_invalidos", "Envía { \"estado\": \"completada\" | \"fallida\", \"mensaje\": \"…\" }.");
        var mensaje = r.Mensaje?.Trim() is { Length: > 0 } m ? (m.Length > LargoMensaje ? m[..LargoMensaje] : m) : null;

        var conexionId = ConexionDe(user);
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        string? estadoActual;
        await using (var cmd = conn.Comando(tx,
            "select estado from solicitud_sincronizacion where id = @id and conexion_id = @c for update", ("id", id), ("c", conexionId)))
            estadoActual = (string?)await cmd.ExecuteScalarAsync();
        if (estadoActual is null) return Resp.Error(404, "no_existe", "La solicitud no existe.");
        if (estadoActual != "en_curso")
            return Resp.Error(409, "solicitud_no_en_curso", $"La solicitud está «{estadoActual}»: solo se puede terminar una en curso.");

        await using (var cmd = conn.Comando(tx,
            "update solicitud_sincronizacion set estado = @e, terminada_en = now(), mensaje = @m where id = @id",
            ("e", r.Estado), ("m", mensaje), ("id", id)))
            await cmd.ExecuteNonQueryAsync();
        var solicitud = await LeerAsync(conn, tx, "s.id = @c", id);
        await tx.CommitAsync();
        return Results.Ok(solicitud);
    }

    // Última solicitud de la conexión, para el panel de estado (null si nunca se pidió).
    public static async Task<Solicitud?> UltimaAsync(NpgsqlDataSource ds, long conexionId)
    {
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await VencerAsync(conn, tx, conexionId);
        var s = await LeerAsync(conn, tx, "s.conexion_id = @c order by s.id desc limit 1", conexionId);
        await tx.CommitAsync();
        return s;
    }

    // Una solicitud tomada que nunca terminó (la herramienta se cayó a mitad) no debe bloquear las siguientes.
    private static async Task VencerAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long conexionId)
    {
        await using var cmd = conn.Comando(tx,
            "update solicitud_sincronizacion set estado = 'vencida', terminada_en = now(), " +
            "mensaje = 'La herramienta no informó el resultado en ' || @min || ' minutos.' " +
            "where conexion_id = @c and estado = 'en_curso' and tomada_en < now() - make_interval(mins => @min)",
            ("c", conexionId), ("min", (int)PlazoEnCurso.TotalMinutes));
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<Solicitud?> LeerAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string condicion, long valor)
    {
        await using var cmd = conn.Comando(tx, $"select {Columnas} where {condicion}", ("c", valor));
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return null;
        DateTime? Fecha(int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateTime>(i);
        return new Solicitud(r.GetInt64(0), r.GetString(1), r.GetFieldValue<DateTime>(2), r.GetString(3),
            Fecha(4), Fecha(5), r.IsDBNull(6) ? null : r.GetString(6));
    }

    private static long ConexionDe(ClaimsPrincipal user) =>
        long.Parse(user.FindFirstValue(AutenticacionConexion.ClaimConexion)!);
}
