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
        g.MapPut("/{id:long}", Editar);
        g.MapDelete("/{id:long}", Eliminar);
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

        var fuenteId = await FuenteAsync(conn, tx, u.OrganizacionId, datos);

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

        await Db.AuditarAsync(conn, tx, u.Id, "factor", id, "crear", null, ParaHistorial(datos));
        await tx.CommitAsync();
        return Results.Created($"/api/v1/factores/{id}", new { id });
    }

    // Mismos campos en crear, editar y eliminar, para que el historial compare igual.
    private static string ParaHistorial(Normalizados d) => JsonSerializer.Serialize(new
    {
        categoria_id = d.CategoriaId,
        descripcion = d.Descripcion,
        region = d.Region,
        unidad = d.Unidad,
        kg_co2e = d.KgCo2e,
        vigente_desde = d.Desde,
        vigente_hasta = d.Hasta,
        fuente = d.Fuente,
        fuente_anio = d.FuenteAnio,
    });

    // Las fuentes de una organización no se comparten: la versión las separa de las de otras
    // organizaciones y del catálogo común (fuente_factor exige nombre, año y versión únicos).
    private static async Task<short> FuenteAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long org, Normalizados d)
    {
        await using var fuente = conn.Comando(tx,
            "insert into fuente_factor (nombre, anio, version, url) values (@n, @a, @v, @url) " +
            "on conflict (nombre, anio, version) do update set url = coalesce(excluded.url, fuente_factor.url) " +
            "returning id",
            ("n", d.Fuente), ("a", (short)d.FuenteAnio), ("v", $"organizacion-{org}"), ("url", d.FuenteUrl));
        return (short)(await fuente.ExecuteScalarAsync())!;
    }

    private enum Acceso { NoExiste, CatalogoComun, UsadoEnPeriodoCerrado, Permitido }

    // Bloquea el factor y dice si la organización puede modificarlo. Si puede, devuelve sus datos para el historial.
    // Un factor de otra organización se trata como inexistente (404), sin revelar que existe.
    private static async Task<(Acceso Acceso, string? Antes)> AccesoAsync(NpgsqlConnection conn, NpgsqlTransaction tx,
        long org, long id)
    {
        bool comun;
        string antes;
        await using (var leer = conn.Comando(tx,
            "select f.organizacion_id is null, jsonb_build_object(" +
            "'categoria_id', f.categoria_id, 'descripcion', f.descripcion, 'region', f.region, " +
            "'unidad', f.unidad_actividad, 'kg_co2e', f.kg_co2e, 'vigente_desde', f.vigente_desde, " +
            "'vigente_hasta', f.vigente_hasta, 'fuente', ff.nombre, 'fuente_anio', ff.anio)::text " +
            "from factor_emision f join fuente_factor ff on ff.id = f.fuente_id " +
            "where f.id = @id and (f.organizacion_id is null or f.organizacion_id = @org) for update of f",
            ("id", id), ("org", org)))
        {
            await using var r = await leer.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return (Acceso.NoExiste, null);
            comun = r.GetBoolean(0);
            antes = r.GetString(1);
        }
        if (comun) return (Acceso.CatalogoComun, null);

        // Cualquier cálculo (vigente o no) de un período cerrado: sus cifras deben seguir apuntando a este factor.
        await using (var cerrado = conn.Comando(tx,
            "select exists(select 1 from calculo_emision ce " +
            "join registro_actividad r on r.id = ce.registro_id join periodo_reporte p on p.id = r.periodo_id " +
            "where ce.factor_id = @id and p.bloqueado)", ("id", id)))
        {
            if ((bool)(await cerrado.ExecuteScalarAsync())!) return (Acceso.UsadoEnPeriodoCerrado, null);
        }
        return (Acceso.Permitido, antes);
    }

    private static IResult? ErrorDeAcceso(Acceso acceso, string verbo) => acceso switch
    {
        Acceso.NoExiste => Resp.Error(404, "no_existe", "El factor no existe."),
        Acceso.CatalogoComun => Resp.Error(403, "catalogo_comun",
            $"Los factores del catálogo común no se pueden {verbo}. Agrega uno propio: al calcular tiene prioridad."),
        Acceso.UsadoEnPeriodoCerrado => Resp.Error(409, "usado_en_periodo_cerrado",
            $"El factor se usó en un período cerrado y no se puede {verbo}. Si cambió, agrega uno nuevo con otra vigencia."),
        _ => null,
    };

    // Edita un factor propio. Los cálculos vigentes que lo usan en períodos abiertos se anulan: hay que recalcular.
    private static async Task<IResult> Editar(long id, DatosFactor d, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        var (error, datos) = Validar(d);
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var (acceso, antes) = await AccesoAsync(conn, tx, u.OrganizacionId, id);
        if (ErrorDeAcceso(acceso, "editar") is { } denegado) return denegado;

        await using (var existe = conn.Comando(tx, "select exists(select 1 from categoria_emision where id = @c)",
            ("c", (short)datos!.CategoriaId)))
        {
            if (!(bool)(await existe.ExecuteScalarAsync())!)
                return Resp.Error(400, "datos_invalidos", "La categoría no existe.");
        }

        var fuenteId = await FuenteAsync(conn, tx, u.OrganizacionId, datos);
        try
        {
            await using var cmd = conn.Comando(tx,
                "update factor_emision set fuente_id = @f, categoria_id = @c, descripcion = @d, region = @r, " +
                "unidad_actividad = @u, kg_co2e = @k, vigente_desde = @desde, vigente_hasta = @hasta where id = @id",
                ("f", fuenteId), ("c", (short)datos.CategoriaId), ("d", datos.Descripcion), ("r", datos.Region),
                ("u", datos.Unidad), ("k", datos.KgCo2e), ("desde", datos.Desde), ("hasta", datos.Hasta), ("id", id));
            await cmd.ExecuteNonQueryAsync();
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Resp.Error(409, "duplicado",
                "Tu organización ya tiene un factor de esa categoría, unidad y región que rige desde la misma fecha.");
        }

        int calculosAnulados;
        await using (var anular = conn.Comando(tx,
            "update calculo_emision set vigente = false where factor_id = @id and vigente", ("id", id)))
            calculosAnulados = await anular.ExecuteNonQueryAsync();

        await Db.AuditarAsync(conn, tx, u.Id, "factor", id, "editar", antes, ParaHistorial(datos));
        await tx.CommitAsync();
        return Results.Ok(new { calculosAnulados });
    }

    // Elimina un factor propio. Sus cálculos en períodos abiertos se borran con él (los registros quedan
    // sin calcular); el historial guarda el factor completo.
    private static async Task<IResult> Eliminar(long id, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var (acceso, antes) = await AccesoAsync(conn, tx, u.OrganizacionId, id);
        if (ErrorDeAcceso(acceso, "eliminar") is { } denegado) return denegado;

        long calculosAnulados;
        await using (var contar = conn.Comando(tx,
            "select count(*) from calculo_emision where factor_id = @id and vigente", ("id", id)))
            calculosAnulados = (long)(await contar.ExecuteScalarAsync())!;
        await using (var calculos = conn.Comando(tx, "delete from calculo_emision where factor_id = @id", ("id", id)))
            await calculos.ExecuteNonQueryAsync();
        await using (var borrar = conn.Comando(tx, "delete from factor_emision where id = @id", ("id", id)))
            await borrar.ExecuteNonQueryAsync();

        await Db.AuditarAsync(conn, tx, u.Id, "factor", id, "eliminar", antes, null);
        await tx.CommitAsync();
        return Results.Ok(new { calculosAnulados });
    }
}
