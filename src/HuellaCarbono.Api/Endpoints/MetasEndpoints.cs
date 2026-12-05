using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

public sealed record DatosAnioBase(int? AnioBase);
public sealed record NuevaMeta(string? Alcance, int? AnioObjetivo, decimal? Porcentaje);

// Año base y metas de reducción de la organización (T9). Todos los roles las consultan; solo el administrador
// las cambia, y cada cambio queda en el historial. El avance se ve en /dashboard/vs-anio-base.
public static class MetasEndpoints
{
    public static void MapMetas(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/organizacion");
        g.MapGet("/metas", Listar).RequireAuthorization("Sesion");
        g.MapPut("/anio-base", CambiarAnioBase).RequireAuthorization("Admin");
        g.MapPost("/metas", Crear).RequireAuthorization("Admin");
        g.MapDelete("/metas/{id:long}", Eliminar).RequireAuthorization("Admin");
    }

    public sealed record Meta(long Id, string? Alcance, int AnioObjetivo, decimal Porcentaje);

    public static async Task<(int? AnioBase, List<Meta> Metas)> CargarAsync(NpgsqlDataSource ds, long organizacionId)
    {
        int? anioBase;
        await using (var cmd = ds.Comando("select anio_base from organizacion where id = @o", ("o", organizacionId)))
            anioBase = await cmd.ExecuteScalarAsync() is short a ? a : null;

        var metas = new List<Meta>();
        await using var leer = ds.Comando(
            "select id, alcance::text, anio_objetivo, porcentaje from meta_reduccion where organizacion_id = @o " +
            "order by anio_objetivo, alcance nulls first",
            ("o", organizacionId));
        await using var r = await leer.ExecuteReaderAsync();
        while (await r.ReadAsync())
            metas.Add(new Meta(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetInt16(2), r.GetDecimal(3)));
        return (anioBase, metas);
    }

    private static async Task<IResult> Listar(ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var (anioBase, metas) = await CargarAsync(ds, user.Usuario().OrganizacionId);
        return Results.Ok(new { anioBase, metas });
    }

    // El año base debe tener período. No se puede quitar ni mover más allá de una meta existente: las metas se
    // miden contra él (primero hay que eliminarlas).
    private static async Task<IResult> CambiarAnioBase(DatosAnioBase d, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        int? anterior;
        await using (var leer = conn.Comando(tx, "select anio_base from organizacion where id = @o for update", ("o", u.OrganizacionId)))
            anterior = await leer.ExecuteScalarAsync() is short a ? a : null;

        if (d.AnioBase is { } anio)
        {
            if (anio is < 1990 or > ReglasMetas.AnioObjetivoMaximo)
                return Resp.Error(400, "datos_invalidos", "El año base no es válido.");
            await using var periodo = conn.Comando(tx,
                "select 1 from periodo_reporte where organizacion_id = @o and anio = @a", ("o", u.OrganizacionId), ("a", (short)anio));
            if (await periodo.ExecuteScalarAsync() is null)
                return Resp.Error(400, "periodo_inexistente", $"No hay un período {anio}. Créalo primero en el inventario.");
        }

        await using (var metas = conn.Comando(tx,
            "select min(anio_objetivo) from meta_reduccion where organizacion_id = @o", ("o", u.OrganizacionId)))
        {
            if (await metas.ExecuteScalarAsync() is short primeraMeta && (d.AnioBase is null || d.AnioBase >= primeraMeta))
                return Resp.Error(409, "metas_incompatibles", d.AnioBase is null
                    ? "Hay metas definidas: elimínalas antes de quitar el año base."
                    : $"Hay una meta para {primeraMeta}: el año base debe ser anterior. Elimina o cambia esa meta primero.");
        }

        if (anterior != d.AnioBase)
        {
            await using (var cmd = conn.Comando(tx, "update organizacion set anio_base = @a where id = @o",
                ("a", d.AnioBase is { } nuevo ? (short)nuevo : (short?)null), ("o", u.OrganizacionId)))
                await cmd.ExecuteNonQueryAsync();
            await Db.AuditarAsync(conn, tx, u.Id, "organizacion", u.OrganizacionId, "editar",
                JsonSerializer.Serialize(new { anio_base = anterior }), JsonSerializer.Serialize(new { anio_base = d.AnioBase }));
        }
        await tx.CommitAsync();
        return Results.Ok(new { anioBase = d.AnioBase });
    }

    private static async Task<IResult> Crear(NuevaMeta n, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        var alcance = string.IsNullOrWhiteSpace(n.Alcance) ? null : n.Alcance.Trim();
        if (n.AnioObjetivo is not { } anioObjetivo || n.Porcentaje is not { } porcentaje)
            return Resp.Error(400, "datos_invalidos", "Indica el año objetivo y el porcentaje de reducción.");

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        int? anioBase;
        await using (var leer = conn.Comando(tx, "select anio_base from organizacion where id = @o for update", ("o", u.OrganizacionId)))
            anioBase = await leer.ExecuteScalarAsync() is short a ? a : null;
        if (anioBase is null)
            return Resp.Error(409, "sin_anio_base", "Define primero el año base de la organización.");

        if (ReglasMetas.ErrorMeta(anioBase.Value, alcance, anioObjetivo, porcentaje) is { } error)
            return Resp.Error(400, "datos_invalidos", error);

        await using (var contar = conn.Comando(tx, "select count(*) from meta_reduccion where organizacion_id = @o", ("o", u.OrganizacionId)))
            if ((long)(await contar.ExecuteScalarAsync())! >= ReglasMetas.MaximoMetas)
                return Resp.Error(409, "limite_metas", $"Se pueden definir hasta {ReglasMetas.MaximoMetas} metas.");

        await using (var duplicada = conn.Comando(tx,
            "select 1 from meta_reduccion where organizacion_id = @o and alcance is not distinct from @al::alcance " +
            "and anio_objetivo = @a", ("o", u.OrganizacionId), ("al", alcance), ("a", (short)anioObjetivo)))
        {
            if (await duplicada.ExecuteScalarAsync() is not null)
                return Resp.Error(409, "meta_duplicada",
                    $"Ya hay una meta para {(alcance is null ? "el total" : $"el Alcance {alcance}")} en {anioObjetivo}.");
        }

        long id;
        await using (var insertar = conn.Comando(tx,
            "insert into meta_reduccion (organizacion_id, alcance, anio_objetivo, porcentaje) " +
            "values (@o, @al::alcance, @a, @p) returning id",
            ("o", u.OrganizacionId), ("al", alcance), ("a", (short)anioObjetivo), ("p", porcentaje)))
            id = (long)(await insertar.ExecuteScalarAsync())!;

        await Db.AuditarAsync(conn, tx, u.Id, "meta_reduccion", id, "crear", null,
            JsonSerializer.Serialize(new { alcance, anio_objetivo = anioObjetivo, porcentaje, anio_base = anioBase }));
        await tx.CommitAsync();
        return Results.Created($"/api/v1/organizacion/metas/{id}", new Meta(id, alcance, anioObjetivo, porcentaje));
    }

    private static async Task<IResult> Eliminar(long id, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var borrar = conn.Comando(tx,
            "delete from meta_reduccion where id = @id and organizacion_id = @o returning alcance::text, anio_objetivo, porcentaje",
            ("id", id), ("o", u.OrganizacionId));
        string? alcance;
        int anioObjetivo;
        decimal porcentaje;
        await using (var r = await borrar.ExecuteReaderAsync())
        {
            if (!await r.ReadAsync()) return Resp.Error(404, "no_existe", "La meta no existe");
            alcance = r.IsDBNull(0) ? null : r.GetString(0);
            anioObjetivo = r.GetInt16(1);
            porcentaje = r.GetDecimal(2);
        }
        await Db.AuditarAsync(conn, tx, u.Id, "meta_reduccion", id, "eliminar",
            JsonSerializer.Serialize(new { alcance, anio_objetivo = anioObjetivo, porcentaje }), null);
        await tx.CommitAsync();
        return Results.NoContent();
    }
}
