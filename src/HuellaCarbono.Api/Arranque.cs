using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api;

public static class Arranque
{
    // Solo en desarrollo: deja listo el usuario demo del seed con una contraseña real (el seed trae un marcador).
    // La contraseña se puede cambiar con Auth:ClaveDemo (por ejemplo con dotnet user-secrets).
    public static async Task PrepararUsuarioDemoAsync(NpgsqlDataSource ds, IConfiguration config, ILogger log)
    {
        try
        {
            await using var cmd = ds.Comando("select hash_clave from usuario where email = 'demo@local'");
            var actual = await cmd.ExecuteScalarAsync() as string;
            if (actual is null || actual.StartsWith("pbkdf2-sha256$")) return;

            var clave = config["Auth:ClaveDemo"] ?? "Demo-huella-2025";
            await using var upd = ds.Comando(
                "update usuario set hash_clave = @h, nombre = case when nombre = '' then 'Usuario demo' else nombre end, " +
                "rol = 'admin', activo = true where email = 'demo@local'",
                ("h", HashClave.Crear(clave)));
            await upd.ExecuteNonQueryAsync();
            log.LogInformation("Usuario demo listo: demo@local (solo desarrollo)");
        }
        catch (PostgresException ex) when (ex.SqlState == "42703")
        {
            log.LogError("Faltan las columnas de usuarios. Aplica db/03_auth.sql a la base de datos y reinicia la API.");
        }
    }
}
