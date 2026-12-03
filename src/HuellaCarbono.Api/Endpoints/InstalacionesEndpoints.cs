using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

public sealed record DatosInstalacion(string? Nombre, string? Tipo, string? Pais, string? Region);

public static class InstalacionesEndpoints
{
    private sealed record Normalizados(string Nombre, string? Tipo, string Pais, string Region);

    public static void MapInstalaciones(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/instalaciones").RequireAuthorization("Admin");
        g.MapPost("", Crear);
        g.MapPut("/{id:long}", Editar);
        g.MapDelete("/{id:long}", Eliminar);
    }

    private static (string? Error, Normalizados? Datos) Validar(DatosInstalacion d)
    {
        var error = Validaciones.ErrorTexto(d.Nombre, "El nombre", 2, 100);
        if (error is not null) return (error, null);

        var tipo = string.IsNullOrWhiteSpace(d.Tipo) ? null : d.Tipo.Trim();
        if (tipo is { Length: > 50 }) return ("El tipo no puede superar los 50 caracteres.", null);

        if (d.Pais is not { Length: 2 } pais || !pais.All(char.IsAsciiLetterUpper))
            return ("Elige un país.", null);

        var region = string.IsNullOrWhiteSpace(d.Region) ? pais : d.Region.Trim().ToUpperInvariant();
        if (region.Length > 20 || !region.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            return ("La región solo puede tener letras, números, guion o guion bajo (máximo 20).", null);

        return (null, new Normalizados(d.Nombre!.Trim(), tipo, pais, region));
    }

    private static async Task<bool> ExisteNombreAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long org,
        string nombre, long? excluirId)
    {
        await using var cmd = conn.Comando(tx,
            "select exists(select 1 from instalacion where organizacion_id = @o and lower(nombre) = lower(@n) " +
            "and (@id::bigint is null or id <> @id::bigint))",
            ("o", org), ("n", nombre), ("id", excluirId));
        return (bool)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task<IResult> Crear(DatosInstalacion d, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        var (error, datos) = Validar(d);
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        if (await ExisteNombreAsync(conn, tx, u.OrganizacionId, datos!.Nombre, null))
            return Resp.Error(409, "duplicada", "Ya existe una instalación con ese nombre.");

        long id;
        await using (var cmd = conn.Comando(tx,
            "insert into instalacion (organizacion_id, nombre, tipo, pais, region) " +
            "values (@o, @n, @t, @p, @r) returning id",
            ("o", u.OrganizacionId), ("n", datos.Nombre), ("t", datos.Tipo), ("p", datos.Pais), ("r", datos.Region)))
            id = (long)(await cmd.ExecuteScalarAsync())!;

        await Db.AuditarAsync(conn, tx, u.Id, "instalacion", id, "crear", null,
            JsonSerializer.Serialize(new { nombre = datos.Nombre, tipo = datos.Tipo, pais = datos.Pais, region = datos.Region }));
        await tx.CommitAsync();
        return Results.Created($"/api/v1/instalaciones/{id}", new { id });
    }

    private static async Task<IResult> Editar(long id, DatosInstalacion d, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        var (error, datos) = Validar(d);
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        string paisActual, regionActual;
        await using (var leer = conn.Comando(tx,
            "select pais, region from instalacion where id = @id and organizacion_id = @org for update",
            ("id", id), ("org", u.OrganizacionId)))
        {
            await using var r = await leer.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return Resp.Error(404, "no_existe", "La instalación no existe.");
            paisActual = r.GetString(0);
            regionActual = r.IsDBNull(1) ? "" : r.GetString(1);
        }

        if (await ExisteNombreAsync(conn, tx, u.OrganizacionId, datos!.Nombre, id))
            return Resp.Error(409, "duplicada", "Ya existe una instalación con ese nombre.");

        await using (var actualizar = conn.Comando(tx,
            "update instalacion set nombre = @n, tipo = @t, pais = @p, region = @r where id = @id",
            ("n", datos.Nombre), ("t", datos.Tipo), ("p", datos.Pais), ("r", datos.Region), ("id", id)))
        {
            await actualizar.ExecuteNonQueryAsync();
        }
        
        var calculosAnulados = 0;
        if (datos.Region != regionActual)
        {
            await using var anular = conn.Comando(tx,
                "update calculo_emision ce set vigente = false " +
                "from registro_actividad r join periodo_reporte p on p.id = r.periodo_id " +
                "where ce.registro_id = r.id and r.instalacion_id = @id and ce.vigente and not p.bloqueado",
                ("id", id));
            calculosAnulados = await anular.ExecuteNonQueryAsync();
        }

        await Db.AuditarAsync(conn, tx, u.Id, "instalacion", id, "editar",
            JsonSerializer.Serialize(new { pais = paisActual, region = regionActual }),
            JsonSerializer.Serialize(new { nombre = datos.Nombre, tipo = datos.Tipo, pais = datos.Pais, region = datos.Region }));
        await tx.CommitAsync();
        return Results.Ok(new { calculosAnulados });
    }

    // Solo se elimina una instalación sin registros de actividad (en ningún período): los registros dependen
    // de ella y borrarla cambiaría inventarios ya hechos. El historial guarda la instalación completa.
    private static async Task<IResult> Eliminar(long id, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        string antes;
        await using (var leer = conn.Comando(tx,
            "select to_jsonb(i)::text from instalacion i where i.id = @id and i.organizacion_id = @org for update",
            ("id", id), ("org", u.OrganizacionId)))
        {
            if (await leer.ExecuteScalarAsync() is not string fila)
                return Resp.Error(404, "no_existe", "La instalación no existe.");
            antes = fila;
        }

        long registros;
        await using (var contar = conn.Comando(tx,
            "select count(*) from registro_actividad where instalacion_id = @id", ("id", id)))
            registros = (long)(await contar.ExecuteScalarAsync())!;
        if (registros > 0)
            return Resp.Error(409, "tiene_registros", registros == 1
                ? "La instalación tiene 1 registro de actividad. Elimínalo o muévelo a otra instalación antes de eliminarla."
                : $"La instalación tiene {registros} registros de actividad. Elimínalos o muévelos a otra instalación antes de eliminarla.");

        // Las reglas de facturas que apuntan a la instalación dejarían de funcionar: hay que cambiarlas primero.
        long reglas;
        await using (var contar = conn.Comando(tx,
            "select (select count(*) from regla_proveedor where instalacion_id = @id) + " +
            "(select count(*) from regla_instalacion where instalacion_id = @id)", ("id", id)))
            reglas = (long)(await contar.ExecuteScalarAsync())!;
        if (reglas > 0)
            return Resp.Error(409, "tiene_reglas", reglas == 1
                ? "Una regla de facturas usa esta instalación. Cámbiala o elimínala en «Reglas de facturas» antes de eliminar la instalación."
                : $"{reglas} reglas de facturas usan esta instalación. Cámbialas o elimínalas en «Reglas de facturas» antes de eliminar la instalación.");

        await using (var borrar = conn.Comando(tx, "delete from instalacion where id = @id", ("id", id)))
            await borrar.ExecuteNonQueryAsync();

        await Db.AuditarAsync(conn, tx, u.Id, "instalacion", id, "eliminar", antes, null);
        await tx.CommitAsync();
        return Results.NoContent();
    }
}
