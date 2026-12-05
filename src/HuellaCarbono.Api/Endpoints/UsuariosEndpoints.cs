using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

// Gestión de usuarios de la propia organización. Solo administradores.
public static class UsuariosEndpoints
{
    public static void MapUsuarios(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/usuarios").RequireAuthorization("Admin");
        g.MapGet("", Listar);
        g.MapPost("", Crear);
        g.MapPut("/{id:long}", Editar);
        g.MapPost("/{id:long}/restablecer-clave", Restablecer);
    }

    private static async Task<IResult> Listar(ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        await using var cmd = ds.Comando(
            "select id, nombre, email, rol::text, activo, debe_cambiar_clave, ultimo_acceso " +
            // Los usuarios técnicos de las conexiones se gestionan en «Conexiones».
            "from usuario where organizacion_id = @org and rol::text <> 'conexion' order by nombre, email",
            ("org", u.OrganizacionId));
        await using var r = await cmd.ExecuteReaderAsync();
        var lista = new List<object>();
        while (await r.ReadAsync())
        {
            lista.Add(new
            {
                id = r.GetInt64(0),
                nombre = r.GetString(1),
                email = r.GetString(2),
                rol = r.GetString(3),
                activo = r.GetBoolean(4),
                debeCambiarClave = r.GetBoolean(5),
                ultimoAcceso = r.IsDBNull(6) ? (DateTime?)null : r.GetFieldValue<DateTime>(6),
            });
        }
        return Results.Ok(lista);
    }

    private static async Task<IResult> Crear(NuevoUsuario n, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        var email = Validaciones.NormalizarEmail(n.Email);
        var error = Validaciones.ErrorTexto(n.Nombre, "El nombre", 2, 100)
            ?? (email is null ? "Ingresa un correo válido." : null)
            ?? (n.Rol is not null && Roles.Todos.Contains(n.Rol) ? null : "Elige un rol válido.")
            ?? (email is null ? null : Validaciones.ErrorClave(n.ClaveTemporal, email));
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);

        try
        {
            await using var conn = await ds.OpenConnectionAsync();
            await using var tx = await conn.BeginTransactionAsync();
            long id;
            await using (var cmd = conn.Comando(tx,
                "insert into usuario (organizacion_id, nombre, email, hash_clave, rol, debe_cambiar_clave) " +
                "values (@o, @n, @e, @h, @r::rol_usuario, true) returning id",
                ("o", u.OrganizacionId), ("n", n.Nombre!.Trim()), ("e", email), ("h", HashClave.Crear(n.ClaveTemporal!)), ("r", n.Rol)))
                id = (long)(await cmd.ExecuteScalarAsync())!;

            await Db.AuditarAsync(conn, tx, u.Id, "usuario", id, "crear", null,
                JsonSerializer.Serialize(new { email, rol = n.Rol }));
            await tx.CommitAsync();
            return Results.Created($"/api/v1/usuarios/{id}", new { id });
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Resp.Error(409, "correo_en_uso", "Ya existe una cuenta con ese correo.");
        }
    }

    private static async Task<IResult> Editar(long id, EdicionUsuario e, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        var error = Validaciones.ErrorTexto(e.Nombre, "El nombre", 2, 100)
            ?? (e.Rol is not null && Roles.Todos.Contains(e.Rol) ? null : "Elige un rol válido.")
            ?? (e.Activo is null ? "Indica si la cuenta está activa." : null);
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);
        var activo = e.Activo!.Value;

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        string rolActual;
        bool activoActual;
        await using (var leer = conn.Comando(tx,
            "select rol::text, activo from usuario where id = @id and organizacion_id = @org and rol::text <> 'conexion' for update",
            ("id", id), ("org", u.OrganizacionId)))
        {
            await using var r = await leer.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return Resp.Error(404, "no_existe", "El usuario no existe.");
            rolActual = r.GetString(0);
            activoActual = r.GetBoolean(1);
        }

        // Siempre debe quedar al menos un administrador activo en la organizacion.
        var dejaDeSerAdminActivo = rolActual == Roles.Admin && activoActual && (e.Rol != Roles.Admin || !activo);
        if (dejaDeSerAdminActivo)
        {
            await using var otros = conn.Comando(tx,
                "select count(*) from usuario where organizacion_id = @org and rol = 'admin' and activo and id <> @id",
                ("org", u.OrganizacionId), ("id", id));
            if ((long)(await otros.ExecuteScalarAsync())! == 0)
                return Resp.Error(409, "ultimo_admin", "Debe quedar al menos un administrador activo.");
        }

        // Si se cambio el rol o estado se sube la version de sesionpara invalidar tokens de acceso.
        await using (var actualizar = conn.Comando(tx,
            "update usuario set nombre = @n, rol = @r::rol_usuario, activo = @a, " +
            "version_sesion = case when rol::text <> @r or activo <> @a then version_sesion + 1 else version_sesion end " +
            "where id = @id",
            ("n", e.Nombre!.Trim()), ("r", e.Rol), ("a", activo), ("id", id)))
        {
            await actualizar.ExecuteNonQueryAsync();
        }

        await Db.AuditarAsync(conn, tx, u.Id, "usuario", id, "editar",
            JsonSerializer.Serialize(new { rol = rolActual, activo = activoActual }),
            JsonSerializer.Serialize(new { rol = e.Rol, activo }));
        await tx.CommitAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> Restablecer(long id, ClaveTemporal c, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        string email;
        await using (var leer = conn.Comando(tx,
            "select email from usuario where id = @id and organizacion_id = @org and rol::text <> 'conexion' for update",
            ("id", id), ("org", u.OrganizacionId)))
        {
            var valor = await leer.ExecuteScalarAsync();
            if (valor is null) return Resp.Error(404, "no_existe", "El usuario no existe.");
            email = (string)valor;
        }

        var error = Validaciones.ErrorClave(c.Clave, email);
        if (error is not null) return Resp.Error(400, "clave_invalida", error);

        await using (var actualizar = conn.Comando(tx,
            "update usuario set hash_clave = @h, debe_cambiar_clave = true, version_sesion = version_sesion + 1, " +
            "intentos_fallidos = 0, bloqueado_hasta = null where id = @id",
            ("h", HashClave.Crear(c.Clave!)), ("id", id)))
        {
            await actualizar.ExecuteNonQueryAsync();
        }

        await Db.AuditarAsync(conn, tx, u.Id, "usuario", id, "restablecer_clave", null, null);
        await tx.CommitAsync();
        return Results.NoContent();
    }
}
