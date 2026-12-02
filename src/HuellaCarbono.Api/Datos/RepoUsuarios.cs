using Npgsql;

namespace HuellaCarbono.Api.Datos;

public sealed record FilaUsuario(
    long Id, long OrganizacionId, string OrganizacionNombre, string Nombre, string Email, string Rol,
    bool Activo, bool DebeCambiarClave, int Version, string Hash, int Intentos, DateTime? BloqueadoHasta,
    DateTime? LogoActualizado = null);

public static class RepoUsuarios
{
    private const string Seleccion =
        "select u.id, u.organizacion_id, o.nombre, u.nombre, u.email, u.rol::text, u.activo, u.debe_cambiar_clave, " +
        "u.version_sesion, u.hash_clave, u.intentos_fallidos, u.bloqueado_hasta, o.logo_actualizado " +
        "from usuario u join organizacion o on o.id = u.organizacion_id ";

    private static FilaUsuario Leer(NpgsqlDataReader r) => new(
        r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5),
        r.GetBoolean(6), r.GetBoolean(7), r.GetInt32(8), r.GetString(9), r.GetInt16(10),
        r.IsDBNull(11) ? null : r.GetFieldValue<DateTime>(11),
        r.IsDBNull(12) ? null : r.GetFieldValue<DateTime>(12));

    public static async Task<FilaUsuario?> PorEmailAsync(NpgsqlDataSource ds, string email)
    {
        await using var cmd = ds.Comando(Seleccion + "where lower(u.email) = @e", ("e", email));
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? Leer(r) : null;
    }

    public static async Task<FilaUsuario?> PorIdAsync(NpgsqlDataSource ds, long id)
    {
        await using var cmd = ds.Comando(Seleccion + "where u.id = @id", ("id", id));
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? Leer(r) : null;
    }

    // La sesión sigue siendo válida solo si el usuario está activo y no cambió su versión de sesión
    // (cambio de contraseña, de rol o desactivación).
    public static async Task<bool> SesionVigenteAsync(NpgsqlDataSource ds, long id, int version)
    {
        await using var cmd = ds.Comando(
            "select 1 from usuario where id = @id and activo and version_sesion = @v", ("id", id), ("v", version));
        return await cmd.ExecuteScalarAsync() is not null;
    }

    // Tras 5 fallos seguidos la cuenta se bloquea 15 minutos.
    public static async Task RegistrarFalloAsync(NpgsqlDataSource ds, long id)
    {
        await using var cmd = ds.Comando(
            "update usuario set " +
            "intentos_fallidos = case when intentos_fallidos + 1 >= 5 then 0 else intentos_fallidos + 1 end, " +
            "bloqueado_hasta = case when intentos_fallidos + 1 >= 5 then now() + interval '15 minutes' else bloqueado_hasta end " +
            "where id = @id", ("id", id));
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task RegistrarAccesoAsync(NpgsqlDataSource ds, long id)
    {
        await using var cmd = ds.Comando(
            "update usuario set intentos_fallidos = 0, bloqueado_hasta = null, ultimo_acceso = now() where id = @id",
            ("id", id));
        await cmd.ExecuteNonQueryAsync();
    }

    // Cambia la contraseña y sube la versión de sesión (cierra las demás sesiones). Devuelve la versión nueva.
    public static async Task<int> ActualizarClaveAsync(NpgsqlDataSource ds, long id, string hash, bool debeCambiar)
    {
        await using var cmd = ds.Comando(
            "update usuario set hash_clave = @h, debe_cambiar_clave = @d, version_sesion = version_sesion + 1, " +
            "intentos_fallidos = 0, bloqueado_hasta = null where id = @id returning version_sesion",
            ("h", hash), ("d", debeCambiar), ("id", id));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    // Crea organización, administrador, período del año actual y una instalación inicial.
    // Devuelve el id del usuario, o null si el correo ya existe.
    public static async Task<long?> CrearCuentaAsync(NpgsqlDataSource ds, string organizacion, string pais,
        string nombre, string email, string hash)
    {
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        try
        {
            long orgId;
            await using (var c1 = conn.Comando(tx,
                "insert into organizacion (nombre, pais, enfoque_limite, anio_base) " +
                "values (@n, @p, 'control_operacional', extract(year from now())::smallint) returning id",
                ("n", organizacion), ("p", pais)))
                orgId = (long)(await c1.ExecuteScalarAsync())!;

            long usuarioId;
            await using (var c2 = conn.Comando(tx,
                "insert into usuario (organizacion_id, nombre, email, hash_clave, rol) " +
                "values (@o, @n, @e, @h, 'admin') returning id",
                ("o", orgId), ("n", nombre), ("e", email), ("h", hash)))
                usuarioId = (long)(await c2.ExecuteScalarAsync())!;

            await using (var c3 = conn.Comando(tx,
                "insert into periodo_reporte (organizacion_id, anio) values (@o, extract(year from now())::smallint)",
                ("o", orgId)))
                await c3.ExecuteNonQueryAsync();

            await using (var c4 = conn.Comando(tx,
                "insert into instalacion (organizacion_id, nombre, tipo, pais, region) " +
                "values (@o, 'Sede principal', 'oficina', @p, @p)",
                ("o", orgId), ("p", pais)))
                await c4.ExecuteNonQueryAsync();

            await tx.CommitAsync();
            return usuarioId;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return null;
        }
    }
}
