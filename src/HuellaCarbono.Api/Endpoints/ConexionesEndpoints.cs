using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

public sealed record DatosConexion(string? Nombre);

// Conexiones con herramientas externas (solo administradores). Cada conexión tiene una llave secreta que
// se muestra una sola vez (al crearla o rotarla) y un usuario técnico que figura como autor de lo que envía.
// Las herramientas usan la llave en /entrada/*. Spec: SPEC-conexiones.md
public static class ConexionesEndpoints
{
    public const int MaximoActivas = 10;

    public static void MapConexiones(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/conexiones").RequireAuthorization("Admin");
        g.MapGet("", Listar);
        g.MapPost("", Crear);
        g.MapPut("/{id:long}", Renombrar);
        g.MapPost("/{id:long}/rotar", Rotar);
        g.MapPost("/{id:long}/revocar", Revocar);
    }

    // Rutas para las herramientas: solo con llave (una cookie de sesión no sirve aquí).
    public static void MapEntrada(this WebApplication app)
    {
        var entrada = app.MapGroup("/entrada")
            .RequireAuthorization(AutenticacionConexion.Politica)
            .RequireRateLimiting(AutenticacionConexion.LimitePeticiones);
        entrada.MapGet("/ping", Ping);
        entrada.MapRecepcion();
    }

    // URL base que la herramienta debe usar. En producción conviene fijarla (Entrada:UrlPublica), porque
    // detrás de un proxy la petición no siempre trae el dominio público.
    private static string UrlBase(HttpRequest req, IConfiguration config) =>
        (config["Entrada:UrlPublica"] is { Length: > 0 } publica ? publica.TrimEnd('/') : $"{req.Scheme}://{req.Host}")
        + "/entrada";

    private static async Task<IResult> Listar(ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        await using var cmd = ds.Comando(
            "select id, nombre, prefijo_llave, activa, creado_en, ultimo_uso, revocada_en from conexion " +
            "where organizacion_id = @o order by activa desc, lower(nombre), id",
            ("o", user.Usuario().OrganizacionId));
        await using var r = await cmd.ExecuteReaderAsync();
        var lista = new List<object>();
        while (await r.ReadAsync())
            lista.Add(new
            {
                id = r.GetInt64(0),
                nombre = r.GetString(1),
                prefijo = r.GetString(2),
                activa = r.GetBoolean(3),
                creadoEn = r.GetFieldValue<DateTime>(4),
                ultimoUso = r.IsDBNull(5) ? (DateTime?)null : r.GetFieldValue<DateTime>(5),
                revocadaEn = r.IsDBNull(6) ? (DateTime?)null : r.GetFieldValue<DateTime>(6),
            });
        return Results.Ok(lista);
    }

    private static async Task<IResult> Crear(DatosConexion d, ClaimsPrincipal user, NpgsqlDataSource ds,
        HttpRequest req, IConfiguration config)
    {
        var error = Validaciones.ErrorTexto(d.Nombre, "El nombre", 2, 60);
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);
        var nombre = d.Nombre!.Trim();
        var u = user.Usuario();
        var llave = LlaveConexion.Generar();

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        // Bloquea la organización para que dos altas simultáneas no superen el límite.
        await using (var bloquear = conn.Comando(tx, "select 1 from organizacion where id = @o for update", ("o", u.OrganizacionId)))
            await bloquear.ExecuteNonQueryAsync();
        await using (var contar = conn.Comando(tx,
            "select count(*) filter (where activa), count(*) filter (where activa and lower(nombre) = lower(@n)) " +
            "from conexion where organizacion_id = @o", ("o", u.OrganizacionId), ("n", nombre)))
        {
            await using var r = await contar.ExecuteReaderAsync();
            await r.ReadAsync();
            if (r.GetInt64(1) > 0)
                return Resp.Error(409, "nombre_duplicado", "Ya hay una conexión activa con ese nombre.");
            if (r.GetInt64(0) >= MaximoActivas)
                return Resp.Error(409, "limite_conexiones",
                    $"Tu organización ya tiene {MaximoActivas} conexiones activas. Revoca alguna que no uses para crear otra.");
        }

        // Usuario técnico: correo interno inexistente y una contraseña aleatoria que nadie conoce.
        // Además el ingreso rechaza el rol 'conexion'.
        long usuarioId;
        await using (var cmd = conn.Comando(tx,
            "insert into usuario (organizacion_id, nombre, email, hash_clave, rol) " +
            "values (@o, @n, @e, @h, 'conexion') returning id",
            ("o", u.OrganizacionId), ("n", nombre), ("e", $"conexion-{Guid.NewGuid():N}@conexiones.invalid"),
            ("h", HashClave.Crear(LlaveConexion.Generar().Texto))))
            usuarioId = (long)(await cmd.ExecuteScalarAsync())!;

        long id;
        await using (var cmd = conn.Comando(tx,
            "insert into conexion (organizacion_id, usuario_id, nombre, prefijo_llave, hash_llave, creada_por) " +
            "values (@o, @u, @n, @p, @h, @c) returning id",
            ("o", u.OrganizacionId), ("u", usuarioId), ("n", nombre), ("p", llave.Prefijo), ("h", llave.Hash), ("c", u.Id)))
            id = (long)(await cmd.ExecuteScalarAsync())!;

        await Db.AuditarAsync(conn, tx, u.Id, "conexion", id, "crear", null,
            JsonSerializer.Serialize(new { nombre, prefijo = llave.Prefijo }));   // nunca la llave
        await tx.CommitAsync();

        return Results.Created($"/api/v1/conexiones/{id}",
            new { id, nombre, prefijo = llave.Prefijo, llave = llave.Texto, urlBase = UrlBase(req, config) });
    }

    private static async Task<IResult> Renombrar(long id, DatosConexion d, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var error = Validaciones.ErrorTexto(d.Nombre, "El nombre", 2, 60);
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);
        var nombre = d.Nombre!.Trim();
        var u = user.Usuario();

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var (existe, activa, nombreAnterior, usuarioId) = await LeerAsync(conn, tx, id, u.OrganizacionId);
        if (!existe) return NoExiste();
        if (!activa) return Revocada();

        try
        {
            await using (var cmd = conn.Comando(tx, "update conexion set nombre = @n where id = @id", ("n", nombre), ("id", id)))
                await cmd.ExecuteNonQueryAsync();
            // El usuario técnico lleva el mismo nombre: es el que aparece como autor en el historial.
            await using (var cmd = conn.Comando(tx, "update usuario set nombre = @n where id = @u", ("n", nombre), ("u", usuarioId)))
                await cmd.ExecuteNonQueryAsync();
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Resp.Error(409, "nombre_duplicado", "Ya hay una conexión activa con ese nombre.");
        }

        await Db.AuditarAsync(conn, tx, u.Id, "conexion", id, "editar",
            JsonSerializer.Serialize(new { nombre = nombreAnterior }), JsonSerializer.Serialize(new { nombre }));
        await tx.CommitAsync();
        return Results.Ok(new { id, nombre });
    }

    private static async Task<IResult> Rotar(long id, ClaimsPrincipal user, NpgsqlDataSource ds,
        HttpRequest req, IConfiguration config)
    {
        var u = user.Usuario();
        var llave = LlaveConexion.Generar();

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var (existe, activa, _, _) = await LeerAsync(conn, tx, id, u.OrganizacionId);
        if (!existe) return NoExiste();
        if (!activa) return Revocada();

        string prefijoAnterior;
        await using (var cmd = conn.Comando(tx,
            "update conexion c set hash_llave = @h, prefijo_llave = @p from conexion antes " +
            "where c.id = @id and antes.id = c.id returning antes.prefijo_llave",
            ("h", llave.Hash), ("p", llave.Prefijo), ("id", id)))
            prefijoAnterior = (string)(await cmd.ExecuteScalarAsync())!;

        await Db.AuditarAsync(conn, tx, u.Id, "conexion", id, "rotar",
            JsonSerializer.Serialize(new { prefijo = prefijoAnterior }),
            JsonSerializer.Serialize(new { prefijo = llave.Prefijo }));
        await tx.CommitAsync();
        return Results.Ok(new { id, prefijo = llave.Prefijo, llave = llave.Texto, urlBase = UrlBase(req, config) });
    }

    private static async Task<IResult> Revocar(long id, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var (existe, activa, nombre, usuarioId) = await LeerAsync(conn, tx, id, u.OrganizacionId);
        if (!existe) return NoExiste();
        if (!activa) return Revocada();

        await using (var cmd = conn.Comando(tx,
            "update conexion set activa = false, revocada_en = now() where id = @id", ("id", id)))
            await cmd.ExecuteNonQueryAsync();
        await using (var cmd = conn.Comando(tx,
            "update usuario set activo = false, version_sesion = version_sesion + 1 where id = @u", ("u", usuarioId)))
            await cmd.ExecuteNonQueryAsync();

        await Db.AuditarAsync(conn, tx, u.Id, "conexion", id, "revocar",
            JsonSerializer.Serialize(new { nombre, activa = true }), JsonSerializer.Serialize(new { nombre, activa = false }));
        await tx.CommitAsync();
        return Results.Ok(new { id, activa = false });
    }

    // Prueba de conexión para la herramienta: confirma que la llave vale y a qué organización entra.
    private static async Task<IResult> Ping(ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        await using var cmd = ds.Comando("select nombre from organizacion where id = @o", ("o", user.Usuario().OrganizacionId));
        var organizacion = (string?)await cmd.ExecuteScalarAsync();
        return Results.Ok(new { organizacion, conexion = user.FindFirstValue(ClaimTypes.Name) });
    }

    // Lee y bloquea la conexión dentro de la transacción. Otra organización = no existe.
    private static async Task<(bool Existe, bool Activa, string Nombre, long UsuarioId)> LeerAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, long id, long org)
    {
        await using var cmd = conn.Comando(tx,
            "select activa, nombre, usuario_id from conexion where id = @id and organizacion_id = @o for update",
            ("id", id), ("o", org));
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? (true, r.GetBoolean(0), r.GetString(1), r.GetInt64(2)) : (false, false, "", 0);
    }

    private static IResult NoExiste() => Resp.Error(404, "no_existe", "La conexión no existe.");
    private static IResult Revocada() => Resp.Error(409, "conexion_revocada", "La conexión está revocada: crea una nueva.");
}
