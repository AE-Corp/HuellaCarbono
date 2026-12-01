using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

public sealed record DatosFactor(
    int? CategoriaId,
    string? Descripcion,
    string? Region,
    string? Unidad,
    decimal? KgCo2e,
    DateOnly? VigenteDesde,
    DateOnly? VigenteHasta,
    string? Fuente,
    int? FuenteAnio,
    string? FuenteUrl);

// Factores de emisión de la organización. El administrador ve el catálogo común (solo lectura) y los
// factores propios de su organización, y puede agregar factores propios. Al calcular, un factor propio
// tiene prioridad sobre el del catálogo común (ver MotorCalculo.SeleccionarFactor).
public static class FactoresEndpoints
{
    // Unidades en que puede expresarse un factor: las que el motor sabe convertir más las que se usan tal cual.
    private static readonly HashSet<string> Unidades =
        ["l", "gal", "m3", "kwh", "mwh", "gj", "mmbtu", "km", "mi", "kg", "t", "lb", "usd"];

    private const decimal KgCo2eMaximo = 1_000_000m;

    private sealed record Normalizados(int CategoriaId, string Descripcion, string? Region, string Unidad,
        decimal KgCo2e, DateOnly Desde, DateOnly? Hasta, string Fuente, int FuenteAnio, string? FuenteUrl);

    public static void MapFactores(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/factores").RequireAuthorization("Admin");
        g.MapGet("", Listar);
        g.MapPost("", Crear);
    }

    private static async Task<IResult> Listar(ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        await using var cmd = ds.Comando(
            "select f.id, f.categoria_id, c.nombre, c.alcance::text, f.descripcion, f.region, f.unidad_actividad, " +
            "f.kg_co2e, f.vigente_desde, f.vigente_hasta, ff.nombre, ff.anio, ff.url, f.organizacion_id is not null " +
            "from factor_emision f " +
            "join categoria_emision c on c.id = f.categoria_id " +
            "join fuente_factor ff on ff.id = f.fuente_id " +
            "where f.organizacion_id is null or f.organizacion_id = @org " +
            // Propios primero; luego por categoría y del más reciente al más antiguo.
            "order by f.organizacion_id is null, f.categoria_id, f.vigente_desde desc, f.id",
            ("org", user.Usuario().OrganizacionId));
        await using var r = await cmd.ExecuteReaderAsync();
        var lista = new List<object>();
        while (await r.ReadAsync())
        {
            lista.Add(new
            {
                id = r.GetInt64(0),
                categoriaId = (int)r.GetInt16(1),
                categoria = r.GetString(2),
                alcance = r.GetString(3),
                descripcion = r.GetString(4),
                region = r.IsDBNull(5) ? null : r.GetString(5),
                unidad = r.GetString(6),
                kgCo2e = r.GetDecimal(7),
                vigenteDesde = r.GetFieldValue<DateOnly>(8),
                vigenteHasta = r.IsDBNull(9) ? (DateOnly?)null : r.GetFieldValue<DateOnly>(9),
                fuente = r.GetString(10),
                fuenteAnio = (int)r.GetInt16(11),
                fuenteUrl = r.IsDBNull(12) ? null : r.GetString(12),
                propio = r.GetBoolean(13),
            });
        }
        return Results.Ok(lista);
    }

    private static (string? Error, Normalizados? Datos) Validar(DatosFactor d)
    {
        if (d.CategoriaId is not { } categoriaId) return ("Elige una categoría.", null);

        var error = Validaciones.ErrorTexto(d.Descripcion, "La descripción", 2, 200)
            ?? Validaciones.ErrorTexto(d.Fuente, "La fuente", 2, 150);
        if (error is not null) return (error, null);

        var unidad = d.Unidad?.Trim().ToLowerInvariant();
        if (unidad is null || !Unidades.Contains(unidad)) return ("Elige una unidad.", null);

        if (d.KgCo2e is not { } kg || kg <= 0 || kg > KgCo2eMaximo)
            return ("El factor debe ser un número mayor que cero (kg CO₂e por unidad).", null);

        string? region = null;
        if (!string.IsNullOrWhiteSpace(d.Region))
        {
            region = d.Region.Trim().ToUpperInvariant();
            if (region.Length > 20 || !region.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
                return ("La región solo puede tener letras, números, guion o guion bajo (máximo 20).", null);
        }

        if (d.VigenteDesde is not { } desde) return ("Indica desde qué fecha rige el factor.", null);
        if (d.VigenteHasta is { } hasta && hasta < desde)
            return ("La fecha de término no puede ser anterior a la de inicio.", null);

        var anioMaximo = DateTime.UtcNow.Year + 1;
        if (d.FuenteAnio is not { } fuenteAnio || fuenteAnio < 1990 || fuenteAnio > anioMaximo)
            return ($"El año de la fuente debe estar entre 1990 y {anioMaximo}.", null);

        string? url = null;
        if (!string.IsNullOrWhiteSpace(d.FuenteUrl))
        {
            url = d.FuenteUrl.Trim();
            if (url.Length > 500 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                return ("El enlace de la fuente debe empezar con http:// o https://.", null);
        }

        return (null, new Normalizados(categoriaId, d.Descripcion!.Trim(), region, unidad, kg, desde,
            d.VigenteHasta, d.Fuente!.Trim(), fuenteAnio, url));
    }

    private static async Task<IResult> Crear(DatosFactor d, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        var (error, datos) = Validar(d);
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var existe = conn.Comando(tx, "select exists(select 1 from categoria_emision where id = @c)",
            ("c", (short)datos!.CategoriaId)))
        {
            if (!(bool)(await existe.ExecuteScalarAsync())!)
                return Resp.Error(400, "datos_invalidos", "La categoría no existe.");
        }

        // Las fuentes de una organización no se comparten: la versión las separa de las de otras
        // organizaciones y del catálogo común (fuente_factor exige nombre, año y versión únicos).
        short fuenteId;
        await using (var fuente = conn.Comando(tx,
            "insert into fuente_factor (nombre, anio, version, url) values (@n, @a, @v, @url) " +
            "on conflict (nombre, anio, version) do update set url = coalesce(excluded.url, fuente_factor.url) " +
            "returning id",
            ("n", datos.Fuente), ("a", (short)datos.FuenteAnio), ("v", $"organizacion-{u.OrganizacionId}"), ("url", datos.FuenteUrl)))
            fuenteId = (short)(await fuente.ExecuteScalarAsync())!;

        long id;
        try
        {
            await using var cmd = conn.Comando(tx,
                "insert into factor_emision (fuente_id, categoria_id, descripcion, region, unidad_actividad, kg_co2e, " +
                "vigente_desde, vigente_hasta, organizacion_id) " +
                "values (@f, @c, @d, @r, @u, @k, @desde, @hasta, @o) returning id",
                ("f", fuenteId), ("c", (short)datos.CategoriaId), ("d", datos.Descripcion), ("r", datos.Region),
                ("u", datos.Unidad), ("k", datos.KgCo2e), ("desde", datos.Desde), ("hasta", datos.Hasta),
                ("o", u.OrganizacionId));
            id = (long)(await cmd.ExecuteScalarAsync())!;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Resp.Error(409, "duplicado",
                "Tu organización ya tiene un factor de esa categoría, unidad y región que rige desde la misma fecha.");
        }

        await Db.AuditarAsync(conn, tx, u.Id, "factor", id, "crear", null, JsonSerializer.Serialize(new
        {
            categoria_id = datos.CategoriaId,
            descripcion = datos.Descripcion,
            region = datos.Region,
            unidad = datos.Unidad,
            kg_co2e = datos.KgCo2e,
            vigente_desde = datos.Desde,
            vigente_hasta = datos.Hasta,
            fuente = datos.Fuente,
            fuente_anio = datos.FuenteAnio,
        }));
        await tx.CommitAsync();
        return Results.Created($"/api/v1/factores/{id}", new { id });
    }
}
