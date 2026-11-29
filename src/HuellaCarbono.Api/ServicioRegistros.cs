using HuellaCarbono.Api.Datos;
using Npgsql;

namespace HuellaCarbono.Api;

public enum ResultadoEdicion { Actualizado, NoExiste, PeriodoBloqueado, EstadoNoEditable, InstalacionInvalida }

public static class ServicioRegistros
{
    // Edita un registro de actividad de la organización indicada. Solo se permiten registros en borrador
    // o revisados y de períodos no bloqueados. El cálculo vigente queda anulado (hay que recalcular)
    // y el cambio se guarda en log_auditoria con el estado anterior y el nuevo.
    public static async Task<ResultadoEdicion> EditarAsync(NpgsqlDataSource ds, long organizacionId, long usuarioId,
        long id, EdicionRegistro e)
    {
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        string estado;
        bool bloqueado;
        string antes;
        await using (var leer = conn.Comando(tx,
            "select r.estado::text, p.bloqueado, to_jsonb(r)::text " +
            "from registro_actividad r join periodo_reporte p on p.id = r.periodo_id " +
            "where r.id = @id and p.organizacion_id = @org for update of r",
            ("id", id), ("org", organizacionId)))
        {
            await using var lector = await leer.ExecuteReaderAsync();
            if (!await lector.ReadAsync()) return ResultadoEdicion.NoExiste;
            estado = lector.GetString(0);
            bloqueado = lector.GetBoolean(1);
            antes = lector.GetString(2);
        }

        if (bloqueado) return ResultadoEdicion.PeriodoBloqueado;
        if (estado is not ("borrador" or "revisado")) return ResultadoEdicion.EstadoNoEditable;

        // La nueva instalación también debe pertenecer a la organización.
        await using (var instalacion = conn.Comando(tx,
            "select exists(select 1 from instalacion where id = @i and organizacion_id = @org)",
            ("i", e.InstalacionId), ("org", organizacionId)))
        {
            if (!(bool)(await instalacion.ExecuteScalarAsync())!) return ResultadoEdicion.InstalacionInvalida;
        }

        await using (var actualizar = conn.Comando(tx,
            "update registro_actividad set instalacion_id = @i, categoria_id = @c, fecha_inicio = @fi, " +
            "fecha_fin = @ff, cantidad = @q, unidad = @u, referencia_doc = @d where id = @id",
            ("i", e.InstalacionId), ("c", (short)e.CategoriaId), ("fi", e.FechaInicio), ("ff", e.FechaFin),
            ("q", e.Cantidad), ("u", e.Unidad), ("d", e.ReferenciaDoc), ("id", id)))
        {
            await actualizar.ExecuteNonQueryAsync();
        }

        await using (var anular = conn.Comando(tx,
            "update calculo_emision set vigente = false where registro_id = @id and vigente", ("id", id)))
        {
            await anular.ExecuteNonQueryAsync();
        }

        await using (var auditar = conn.Comando(tx,
            "insert into log_auditoria (usuario_id, entidad, entidad_id, accion, antes, despues) " +
            "select @u, 'registro_actividad', r.id, 'editar', @antes::jsonb, to_jsonb(r) " +
            "from registro_actividad r where r.id = @id",
            ("u", usuarioId), ("antes", antes), ("id", id)))
        {
            await auditar.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return ResultadoEdicion.Actualizado;
    }
}
