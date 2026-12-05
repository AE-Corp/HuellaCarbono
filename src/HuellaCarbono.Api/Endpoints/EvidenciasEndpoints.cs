using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

// El archivo viaja en base64 dentro de JSON, igual que el logo y las importaciones.
public sealed record NuevaEvidencia(string? Nombre, string? ContenidoBase64);

// Evidencias de un registro: archivos de respaldo (factura, boleta, foto del medidor, XML del DTE).
// Todos los roles las ven y descargan; admin y analista las adjuntan y eliminan. Cada cambio queda en el historial.
// - Adjuntar: con el período abierto, en cualquier estado del registro (respaldar no cambia la cifra).
// - Eliminar: con el período abierto y el registro en borrador o revisado; uno aprobado conserva su respaldo.
public static class EvidenciasEndpoints
{
    public static void MapEvidencias(this RouteGroupBuilder api)
    {
        api.MapGet("/registros/{id:long}/evidencias", Listar).RequireAuthorization("Sesion");
        api.MapPost("/registros/{id:long}/evidencias", Adjuntar).RequireAuthorization("Escritura");
        api.MapGet("/evidencias/{id:long}/descargar", Descargar).RequireAuthorization("Sesion");
        api.MapDelete("/evidencias/{id:long}", Eliminar).RequireAuthorization("Escritura");
    }

    private const string DeLaOrganizacion =
        "join registro_actividad r on r.id = e.registro_id " +
        "join periodo_reporte p on p.id = r.periodo_id and p.organizacion_id = @org ";

    private static IResult RegistroNoExiste() => Resp.Error(404, "registro_no_encontrado", "No se encontró el registro.");

    private static async Task<IResult> Listar(long id, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var org = user.Usuario().OrganizacionId;
        await using (var existe = ds.Comando(
            "select 1 from registro_actividad r join periodo_reporte p on p.id = r.periodo_id and p.organizacion_id = @org " +
            "where r.id = @id", ("id", id), ("org", org)))
            if (await existe.ExecuteScalarAsync() is null) return RegistroNoExiste();

        await using var cmd = ds.Comando(
            "select e.id, e.nombre_archivo, e.tipo_contenido, e.tamano, e.hash_sha256, e.subido_en, u.nombre " +
            "from evidencia e " + DeLaOrganizacion +
            "left join usuario u on u.id = e.subido_por " +
            "where e.registro_id = @id order by e.subido_en, e.id",
            ("id", id), ("org", org));
        await using var r = await cmd.ExecuteReaderAsync();
        var lista = new List<object>();
        while (await r.ReadAsync())
            lista.Add(new
            {
                id = r.GetInt64(0),
                nombre = r.GetString(1),
                tipoContenido = r.IsDBNull(2) ? null : r.GetString(2),
                tamano = r.IsDBNull(3) ? (int?)null : r.GetInt32(3),
                hashSha256 = r.GetString(4),
                subidoEn = r.GetDateTime(5),
                subidoPor = r.IsDBNull(6) ? null : r.GetString(6),
            });
        return Results.Ok(lista);
    }

    private static async Task<IResult> Adjuntar(long id, NuevaEvidencia n, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        byte[] contenido;
        try
        {
            contenido = Convert.FromBase64String(n.ContenidoBase64 ?? "");
        }
        catch (FormatException)
        {
            return Resp.Error(400, "archivo_invalido", "El archivo no se pudo leer.");
        }
        if (contenido.Length == 0) return Resp.Error(400, "archivo_invalido", "El archivo está vacío.");
        if (contenido.Length > ReglasEvidencia.TamanoMaximo)
            return Resp.Error(400, "archivo_muy_grande", $"El archivo supera los {ReglasEvidencia.TamanoMaximo / 1024 / 1024} MB.");
        if (ReglasEvidencia.Tipo(contenido) is not { } tipo)
            return Resp.Error(400, "tipo_no_permitido", "Solo se aceptan PDF, imágenes (PNG, JPG, WEBP) y XML.");

        var nombre = ReglasEvidencia.Nombre(n.Nombre, tipo);
        var hash = Convert.ToHexStringLower(SHA256.HashData(contenido));

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        bool bloqueado;
        await using (var leer = conn.Comando(tx,
            "select p.bloqueado from registro_actividad r join periodo_reporte p on p.id = r.periodo_id " +
            "where r.id = @id and p.organizacion_id = @org for update of r",
            ("id", id), ("org", u.OrganizacionId)))
        {
            if (await leer.ExecuteScalarAsync() is not bool b) return RegistroNoExiste();
            bloqueado = b;
        }
        if (bloqueado) return Resp.Error(409, "periodo_bloqueado", "El período está cerrado y no admite cambios");

        await using (var contar = conn.Comando(tx,
            "select count(*), coalesce(bool_or(hash_sha256 = @h), false) from evidencia where registro_id = @id",
            ("id", id), ("h", hash)))
        await using (var r = await contar.ExecuteReaderAsync())
        {
            await r.ReadAsync();
            if (r.GetBoolean(1))
                return Resp.Error(409, "evidencia_duplicada", "Ese archivo ya está adjunto a este registro.");
            if (r.GetInt64(0) >= ReglasEvidencia.MaximoPorRegistro)
                return Resp.Error(409, "limite_evidencias", $"Un registro admite hasta {ReglasEvidencia.MaximoPorRegistro} evidencias.");
        }

        long evidenciaId;
        DateTime subidoEn;
        string? subidoPor;
        await using (var insertar = conn.Comando(tx,
            "insert into evidencia (registro_id, nombre_archivo, hash_sha256, tipo_contenido, tamano, contenido, subido_por) " +
            "values (@r, @n, @h, @t, @s, @c, @u) returning id, subido_en, (select nombre from usuario where id = @u)",
            ("r", id), ("n", nombre), ("h", hash), ("t", tipo), ("s", contenido.Length), ("c", contenido), ("u", u.Id)))
        await using (var r = await insertar.ExecuteReaderAsync())
        {
            await r.ReadAsync();
            evidenciaId = r.GetInt64(0);
            subidoEn = r.GetDateTime(1);
            subidoPor = r.IsDBNull(2) ? null : r.GetString(2);
        }

        await Db.AuditarAsync(conn, tx, u.Id, "evidencia", evidenciaId, "crear", null, JsonSerializer.Serialize(new
        {
            registro_id = id, nombre_archivo = nombre, tipo_contenido = tipo, tamano = contenido.Length, hash_sha256 = hash,
        }));
        await tx.CommitAsync();
        return Results.Created($"/api/v1/evidencias/{evidenciaId}/descargar", new
        {
            id = evidenciaId, nombre, tipoContenido = tipo, tamano = contenido.Length, hashSha256 = hash, subidoEn,
            subidoPor,
        });
    }

    private static async Task<IResult> Descargar(long id, ClaimsPrincipal user, NpgsqlDataSource ds, HttpContext http)
    {
        await using var cmd = ds.Comando(
            "select e.nombre_archivo, e.tipo_contenido, e.contenido from evidencia e " + DeLaOrganizacion +
            "where e.id = @id and e.contenido is not null",
            ("id", id), ("org", user.Usuario().OrganizacionId));
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return Resp.Error(404, "no_existe", "La evidencia no existe");

        // Siempre como descarga y sin adivinar el tipo: un archivo subido nunca se abre dentro de la aplicación.
        http.Response.Headers.XContentTypeOptions = "nosniff";
        http.Response.Headers.CacheControl = "private, no-store";
        return Results.File(r.GetFieldValue<byte[]>(2), r.IsDBNull(1) ? "application/octet-stream" : r.GetString(1),
            fileDownloadName: r.GetString(0));
    }

    private static async Task<IResult> Eliminar(long id, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        long registroId;
        string nombre, hash, estado;
        bool bloqueado;
        await using (var leer = conn.Comando(tx,
            "select e.registro_id, e.nombre_archivo, e.hash_sha256, r.estado::text, p.bloqueado from evidencia e " +
            DeLaOrganizacion + "where e.id = @id for update of e, r",
            ("id", id), ("org", u.OrganizacionId)))
        await using (var r = await leer.ExecuteReaderAsync())
        {
            if (!await r.ReadAsync()) return Resp.Error(404, "no_existe", "La evidencia no existe");
            (registroId, nombre, hash, estado, bloqueado) = (r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4));
        }
        if (bloqueado) return Resp.Error(409, "periodo_bloqueado", "El período está cerrado y no admite cambios");
        if (estado is not ("borrador" or "revisado"))
            return Resp.Error(409, "registro_no_editable",
                "El registro está aprobado: su respaldo no se puede eliminar. El revisor debe rechazarlo primero.");

        await using (var borrar = conn.Comando(tx, "delete from evidencia where id = @id", ("id", id)))
            await borrar.ExecuteNonQueryAsync();
        await Db.AuditarAsync(conn, tx, u.Id, "evidencia", id, "eliminar",
            JsonSerializer.Serialize(new { registro_id = registroId, nombre_archivo = nombre, hash_sha256 = hash }), null);
        await tx.CommitAsync();
        return Results.NoContent();
    }
}
