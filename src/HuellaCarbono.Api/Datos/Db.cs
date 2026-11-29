using Npgsql;

namespace HuellaCarbono.Api.Datos;

public static class Db
{
    public static NpgsqlCommand Comando(this NpgsqlConnection c, NpgsqlTransaction t, string sql,
        params (string Nombre, object? Valor)[] parametros)
    {
        var cmd = new NpgsqlCommand(sql, c, t);
        foreach (var (nombre, valor) in parametros) cmd.Parameters.AddWithValue(nombre, valor ?? DBNull.Value);
        return cmd;
    }

    public static NpgsqlCommand Comando(this NpgsqlDataSource ds, string sql,
        params (string Nombre, object? Valor)[] parametros)
    {
        var cmd = ds.CreateCommand(sql);
        foreach (var (nombre, valor) in parametros) cmd.Parameters.AddWithValue(nombre, valor ?? DBNull.Value);
        return cmd;
    }

    // Registro de cambios. Nunca se guardan contraseñas ni hashes: quien llama arma el JSON con campos explícitos.
    public static async Task AuditarAsync(NpgsqlConnection c, NpgsqlTransaction t, long usuarioId,
        string entidad, long entidadId, string accion, string? antes, string? despues)
    {
        await using var cmd = c.Comando(t,
            "insert into log_auditoria (usuario_id, entidad, entidad_id, accion, antes, despues) " +
            "values (@u, @e, @i, @a, @antes::jsonb, @despues::jsonb)",
            ("u", usuarioId), ("e", entidad), ("i", entidadId), ("a", accion), ("antes", antes), ("despues", despues));
        await cmd.ExecuteNonQueryAsync();
    }
}
