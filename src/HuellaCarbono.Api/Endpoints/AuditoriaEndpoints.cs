using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

// Consulta del historial de cambios (log_auditoria). Solo lectura, para administradores y auditores.
// La tabla no guarda la organización: se limita a los cambios hechos por usuarios de la organización actual.
public static class AuditoriaEndpoints
{
    private static readonly string[] Entidades = ["registro_actividad", "instalacion", "usuario", "periodo", "factor"];
    private const int TamanoPorDefecto = 50;
    private const int TamanoMaximo = 100;

    // La tabla no guarda la organización: se filtra por la del usuario que hizo el cambio.
    private const string DesdeYFiltro =
        "from log_auditoria l join usuario u on u.id = l.usuario_id " +
        "where u.organizacion_id = @org " +
        "and (@e::text is null or l.entidad = @e::text) " +
        "and (@i::bigint is null or l.entidad_id = @i::bigint) " +
        "and (@d::date is null or l.creado_en >= @d::date) " +
        "and (@h::date is null or l.creado_en < @h::date + 1)";

    public static void MapAuditoria(this RouteGroupBuilder api)
    {
        api.MapGet("/auditoria", Listar).RequireAuthorization("Auditoria");
    }

    private static async Task<IResult> Listar(ClaimsPrincipal user, NpgsqlDataSource ds,
        string? entidad, long? id, DateOnly? desde, DateOnly? hasta, int? pagina, int? tamano)
    {
        entidad = string.IsNullOrWhiteSpace(entidad) ? null : entidad.Trim();
        if (entidad is not null && !Entidades.Contains(entidad))
            return Resp.Error(400, "datos_invalidos", "La entidad no es válida.");
        if (desde is not null && hasta is not null && hasta < desde)
            return Resp.Error(400, "datos_invalidos", "La fecha final no puede ser anterior a la inicial.");

        var pag = Math.Max(pagina ?? 1, 1);
        var tam = Math.Clamp(tamano ?? TamanoPorDefecto, 1, TamanoMaximo);

        (string, object?)[] filtro =
            [("org", user.Usuario().OrganizacionId), ("e", entidad), ("i", id), ("d", desde), ("h", hasta)];

        // Total de entradas con el filtro, para que la pantalla muestre "X–Y de Z" y el número de páginas.
        int total;
        await using (var contar = ds.Comando("select count(*) " + DesdeYFiltro, filtro))
            total = (int)(long)(await contar.ExecuteScalarAsync())!;

        await using var cmd = ds.Comando(
            "select l.id, l.creado_en, l.entidad, l.entidad_id, l.accion, l.antes::text, l.despues::text, " +
            "u.id, u.nombre, u.email " + DesdeYFiltro +
            " order by l.creado_en desc, l.id desc limit @lim offset @off",
            [.. filtro, ("lim", tam), ("off", (pag - 1) * tam)]);

        await using var r = await cmd.ExecuteReaderAsync();
        var elementos = new List<object>();
        while (await r.ReadAsync())
        {
            elementos.Add(new
            {
                id = r.GetInt64(0),
                fecha = r.GetFieldValue<DateTime>(1),
                entidad = r.GetString(2),
                entidadId = r.GetInt64(3),
                accion = r.GetString(4),
                antes = r.IsDBNull(5) ? (JsonElement?)null : JsonDocument.Parse(r.GetString(5)).RootElement,
                despues = r.IsDBNull(6) ? (JsonElement?)null : JsonDocument.Parse(r.GetString(6)).RootElement,
                usuario = new { id = r.GetInt64(7), nombre = r.GetString(8), email = r.GetString(9) },
            });
        }

        var hayMas = (long)pag * tam < total;
        return Results.Ok(new { elementos, pagina = pag, tamano = tam, total, hayMas });
    }
}
