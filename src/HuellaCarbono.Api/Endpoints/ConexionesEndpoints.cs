using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Facturas;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

// Tipo: "envio" (por defecto, la herramienta envía con llave) o "lectura" (Huella lee la base; requiere Lectura).
public sealed record DatosConexion(string? Nombre, string? Tipo = null, DatosLectura? Lectura = null);

// Conexiones con herramientas externas (solo administradores). Cada conexión tiene una llave secreta que
// se muestra una sola vez (al crearla o rotarla) y un usuario técnico que figura como autor de lo que envía.
// Las herramientas usan la llave en /entrada/*.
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
        g.MapGet("/{id:long}/estado", Estado);
        g.MapSolicitudesAdmin();
        g.MapLectura();
        g.MapPost("/reprocesar-facturas", Reprocesar);
    }

    // Rutas para las herramientas: solo con llave (una cookie de sesión no sirve aquí).
    public static void MapEntrada(this WebApplication app)
    {
        var entrada = app.MapGroup("/entrada")
            .RequireAuthorization(AutenticacionConexion.Politica)
            .RequireRateLimiting(AutenticacionConexion.LimitePeticiones);
        entrada.MapGet("/ping", Ping);
        entrada.MapPost("/inventario", InformarInventario);
        entrada.MapSolicitudesEntrada();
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
            "select id, nombre, prefijo_llave, activa, creado_en, ultimo_uso, revocada_en, tipo from conexion " +
            "where organizacion_id = @o order by activa desc, lower(nombre), id",
            ("o", user.Usuario().OrganizacionId));
        var filas = new List<(long Id, string Nombre, string? Prefijo, bool Activa, DateTime CreadoEn, DateTime? UltimoUso, DateTime? RevocadaEn, string Tipo)>();
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync())
                filas.Add((r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetBoolean(3), r.GetFieldValue<DateTime>(4),
                    r.IsDBNull(5) ? null : r.GetFieldValue<DateTime>(5), r.IsDBNull(6) ? null : r.GetFieldValue<DateTime>(6), r.GetString(7)));

        var org = user.Usuario().OrganizacionId;
        var lecturas = await LecturaEndpoints.InfoAsync(ds, org);
        var lista = new List<object>();
        foreach (var c in filas)
        {
            // Solo el resumen: el detalle de diferencias está en /conexiones/{id}/estado.
            var s = await ServicioSincronizacion.CompararAsync(ds, org, c.Id, maximoDiferencias: 0);
            lista.Add(new
            {
                id = c.Id,
                nombre = c.Nombre,
                tipo = c.Tipo,
                prefijo = c.Prefijo,
                activa = c.Activa,
                creadoEn = c.CreadoEn,
                ultimoUso = c.UltimoUso,
                revocadaEn = c.RevocadaEn,
                estadoConexion = EstadoConexion(c.Activa, c.UltimoUso, lecturas.GetValueOrDefault(c.Id)),
                lectura = lecturas.GetValueOrDefault(c.Id),
                sincronizacion = s is null ? null : new
                {
                    estado = s.Estado,
                    informadoEn = s.InformadoEn,
                    vigente = s.Vigente,
                    diferencias = s.Faltan + s.Desactualizadas + s.Rechazadas,
                },
            });
        }
        return Results.Ok(lista);
    }

    private static async Task<IResult> Crear(DatosConexion d, ClaimsPrincipal user, NpgsqlDataSource ds,
        HttpRequest req, IConfiguration config, ServicioLectura lectura, CancellationToken ct)
    {
        var error = Validaciones.ErrorTexto(d.Nombre, "El nombre", 2, 60);
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);
        var tipo = d.Tipo?.Trim().ToLowerInvariant() ?? "envio";
        if (tipo is not ("envio" or "lectura"))
            return Resp.Error(400, "datos_invalidos", "El tipo debe ser «envio» (la herramienta envía) o «lectura» (Huella lee la base).");
        var nombre = d.Nombre!.Trim();
        var u = user.Usuario();

        // Lectura: se prueba la conexión antes de guardar (y antes de bloquear nada, porque puede tardar).
        AccesoFuente? acceso = null;
        var intervalo = 0;
        if (tipo == "lectura")
        {
            (acceso, intervalo, error) = LecturaEndpoints.Validar(d.Lectura);
            if (error is not null) return Resp.Error(400, "datos_invalidos", error);
            try { await lectura.ProbarAsync(acceso!, ct); }
            catch (ErrorLectura e) { return LecturaEndpoints.ErrorDe(e); }
        }
        // Una conexión de lectura no tiene llave: Huella es la que se conecta.
        var llave = tipo == "envio" ? LlaveConexion.Generar() : null;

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
            "insert into conexion (organizacion_id, usuario_id, nombre, prefijo_llave, hash_llave, creada_por, tipo) " +
            "values (@o, @u, @n, @p, @h, @c, @t) returning id",
            ("o", u.OrganizacionId), ("u", usuarioId), ("n", nombre), ("p", llave?.Prefijo), ("h", llave?.Hash), ("c", u.Id), ("t", tipo)))
            id = (long)(await cmd.ExecuteScalarAsync())!;

        if (llave is null)
        {
            await using (var cmd = conn.Comando(tx,
                "insert into conexion_lectura (conexion_id, host, puerto, base_datos, usuario, clave_cifrada, vista, intervalo_minutos) " +
                "values (@id, @h, @p, @b, @u, @c, @v, @i)",
                ("id", id), ("h", acceso!.Host), ("p", acceso.Puerto), ("b", acceso.BaseDatos), ("u", acceso.Usuario),
                ("c", lectura.Cifrar(acceso.Clave)), ("v", acceso.Vista), ("i", intervalo)))
                await cmd.ExecuteNonQueryAsync();
            await Db.AuditarAsync(conn, tx, u.Id, "conexion", id, "crear", null,
                JsonSerializer.Serialize(new Dictionary<string, object>(LecturaEndpoints.Auditable(acceso, intervalo))
                    { ["nombre"] = nombre, ["tipo"] = tipo }));   // nunca la clave
            await tx.CommitAsync();
            lectura.Despertar();   // primera lectura de inmediato
            return Results.Created($"/api/v1/conexiones/{id}", new { id, nombre, tipo });
        }

        await Db.AuditarAsync(conn, tx, u.Id, "conexion", id, "crear", null,
            JsonSerializer.Serialize(new { nombre, prefijo = llave.Prefijo }));   // nunca la llave
        await tx.CommitAsync();

        return Results.Created($"/api/v1/conexiones/{id}",
            new { id, nombre, tipo, prefijo = llave.Prefijo, llave = llave.Texto, urlBase = UrlBase(req, config) });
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
        await using (var tipo = conn.Comando(tx, "select tipo from conexion where id = @id", ("id", id)))
            if ((string?)await tipo.ExecuteScalarAsync() == "lectura")
                return Resp.Error(409, "no_aplica", "Una conexión de lectura no tiene llave: para cambiar el acceso, edita sus datos.");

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

    // Inventario de la fuente: la herramienta informa qué documentos tiene y recibe qué le falta enviar.
    private static async Task<IResult> InformarInventario(HttpRequest req, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        const int maximoBytes = 4_000_000;
        var (cuerpo, demasiado) = await RecepcionEndpoints.LeerCuerpoAsync(req, maximoBytes);
        if (demasiado is not null)
            return Resp.Error(413, "inventario_grande", "El inventario supera los 4 MB. Envía hasta 20 000 documentos.");

        DatosInventario? datos;
        try { datos = JsonSerializer.Deserialize<DatosInventario>(cuerpo, JsonSerializerOptions.Web); }
        catch (JsonException) { return Resp.Error(400, "inventario_invalido", "El cuerpo no es un JSON válido."); }

        var (documentos, error) = ServicioSincronizacion.Validar(datos);
        if (error is not null) return Resp.Error(400, "inventario_invalido", error);

        var conexionId = long.Parse(user.FindFirstValue(AutenticacionConexion.ClaimConexion)!);
        var s = await ServicioSincronizacion.GuardarAsync(ds, user.Usuario().OrganizacionId, conexionId, documentos,
            maximoDiferencias: 1000);
        return Results.Ok(s);
    }

    // Panel de estado de una conexión: contacto, entregas recibidas y sincronización con la fuente.
    private static async Task<IResult> Estado(long id, ClaimsPrincipal user, NpgsqlDataSource ds, HttpRequest req, IConfiguration config)
    {
        var org = user.Usuario().OrganizacionId;
        string nombre, tipo;
        string? prefijo;
        bool activa;
        DateTime? ultimoUso;
        await using (var cmd = ds.Comando(
            "select nombre, prefijo_llave, activa, ultimo_uso, tipo from conexion where id = @id and organizacion_id = @o",
            ("id", id), ("o", org)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return NoExiste();
            (nombre, prefijo, activa, ultimoUso, tipo) = (r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetBoolean(2),
                r.IsDBNull(3) ? null : r.GetFieldValue<DateTime>(3), r.GetString(4));
        }
        var infoLectura = (await LecturaEndpoints.InfoAsync(ds, org, id)).GetValueOrDefault(id);

        object entregas;
        await using (var cmd = ds.Comando(
            "select count(*), count(*) filter (where estado = 'recibida'), count(*) filter (where estado = 'sin_leer'), " +
            "count(*) filter (where estado = 'rechazada'), " +
            "(select count(*) from entrega_documento d join entrega e2 on e2.id = d.entrega_id where e2.conexion_id = @c and e2.organizacion_id = @o) " +
            "from entrega where conexion_id = @c and organizacion_id = @o", ("c", id), ("o", org)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            await r.ReadAsync();
            entregas = new { total = r.GetInt64(0), recibidas = r.GetInt64(1), sinLeer = r.GetInt64(2), rechazadas = r.GetInt64(3), documentos = r.GetInt64(4) };
        }

        var ultimas = new List<object>();
        await using (var cmd = ds.Comando(
            "select e.id, e.archivo, e.estado, e.recibida_en, (select count(*) from entrega_documento d where d.entrega_id = e.id) " +
            "from entrega e where e.conexion_id = @c and e.organizacion_id = @o order by e.id desc limit 10", ("c", id), ("o", org)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                ultimas.Add(new { id = r.GetInt64(0), archivo = r.GetString(1), estado = r.GetString(2), recibidaEn = r.GetFieldValue<DateTime>(3), documentos = r.GetInt64(4) });
        }

        return Results.Ok(new
        {
            id,
            nombre,
            tipo,
            prefijo,
            activa,
            ultimoUso,
            urlBase = UrlBase(req, config),
            estadoConexion = EstadoConexion(activa, ultimoUso, infoLectura),
            lectura = infoLectura,
            entregas,
            ultimasEntregas = ultimas,
            sincronizacion = await ServicioSincronizacion.CompararAsync(ds, org, id, maximoDiferencias: 500),
            ultimaSolicitud = await SincronizacionEndpoints.UltimaAsync(ds, id),
            facturas = await FacturasAsync(ds, org, id),
        });
    }

    // Qué pasó con los documentos que llegaron por la conexión: cuántos se registraron y qué falta resolver.
    private static async Task<object> FacturasAsync(NpgsqlDataSource ds, long org, long conexionId)
    {
        object totales;
        await using (var cmd = ds.Comando(
            "select count(*) filter (where d.estado = 'pendiente'), count(*) filter (where d.estado = 'procesado'), " +
            "count(*) filter (where d.estado = 'por_asignar'), count(*) filter (where d.estado = 'rechazado'), " +
            "(select count(*) from registro_actividad r join entrega_documento d2 on d2.id = r.entrega_documento_id " +
            " join entrega e2 on e2.id = d2.entrega_id where e2.conexion_id = @c and e2.organizacion_id = @o) " +
            "from entrega_documento d join entrega e on e.id = d.entrega_id where e.conexion_id = @c and e.organizacion_id = @o",
            ("c", conexionId), ("o", org)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            await r.ReadAsync();
            totales = new { pendientes = r.GetInt64(0), procesadas = r.GetInt64(1), porAsignar = r.GetInt64(2), rechazadas = r.GetInt64(3), registros = r.GetInt64(4) };
        }

        var problemas = new List<object>();
        await using (var cmd = ds.Comando(
            "select d.clave, d.estado, d.motivos::text, d.procesado_en, e.id from entrega_documento d join entrega e on e.id = d.entrega_id " +
            "where e.conexion_id = @c and e.organizacion_id = @o and d.estado in ('por_asignar', 'rechazado') " +
            "order by d.estado desc, d.clave limit 200", ("c", conexionId), ("o", org)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                problemas.Add(new
                {
                    clave = r.GetString(0),
                    estado = r.GetString(1),
                    motivos = JsonSerializer.Deserialize<List<MotivoPendiente>>(r.GetString(2), JsonSerializerOptions.Web),
                    procesadoEn = r.IsDBNull(3) ? (DateTime?)null : r.GetFieldValue<DateTime>(3),
                    entregaId = r.GetInt64(4),
                });
        }
        return new { totales, problemas };
    }

    // «Reprocesar»: lo por asignar o rechazado de la organización vuelve a la cola (p. ej. tras corregir una regla).
    private static async Task<IResult> Reprocesar(ClaimsPrincipal user, NpgsqlDataSource ds, ServicioProcesamiento procesamiento)
    {
        var reintentados = await ServicioProcesamiento.ReintentarAsync(ds, user.Usuario().OrganizacionId);
        if (reintentados > 0) procesamiento.Despertar();
        return Results.Ok(new { reintentados });
    }

    // Sin contacto en 24 h se avisa: una integración típica envía al menos una vez al día.
    public static readonly TimeSpan SinContactoTras = TimeSpan.FromHours(24);

    // Envío: según el último uso de la llave. Lectura: según cómo terminó la última lectura de Huella.
    private static string EstadoConexion(bool activa, DateTime? ultimoUso, InfoLectura? lectura) =>
        !activa ? "revocada"
        : lectura is not null ? (lectura.UltimoError is not null ? "error" : lectura.UltimaLecturaEn is null ? "nunca" : "conectada")
        : ultimoUso is null ? "nunca"
        : DateTime.UtcNow - ultimoUso.Value < SinContactoTras ? "conectada"
        : "sin_contacto";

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
