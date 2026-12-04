using HuellaCarbono.Api.Datos;
using Npgsql;

namespace HuellaCarbono.Api;

public enum ResultadoEdicion { Actualizado, NoExiste, PeriodoBloqueado, EstadoNoEditable, InstalacionInvalida, DocumentoDuplicado }

public static class ServicioRegistros
{
    public const int LargoMaximoDocumento = 100;

    // Número de factura o documento: sin espacios en los extremos; vacío equivale a "sin documento".
    public static string? NormalizarDocumento(string? documento) =>
        string.IsNullOrWhiteSpace(documento) ? null : documento.Trim();

    // Una factura se registra una sola vez por organización (en cualquier período, categoría o instalación).
    // Se compara sin distinguir mayúsculas. Devuelve el registro que ya la usa, o null si está libre.
    // El bloqueo de la transacción (uno por organización) evita que dos personas guarden la misma factura a la vez.
    public static async Task<RegistroConDocumento?> BuscarDocumentoAsync(NpgsqlConnection conn, NpgsqlTransaction tx,
        long organizacionId, string documento, long? excluirId)
    {
        await BloquearDocumentosAsync(conn, tx, organizacionId);

        await using var cmd = conn.Comando(tx,
            "select r.id, p.anio, r.referencia_doc from registro_actividad r join periodo_reporte p on p.id = r.periodo_id " +
            "where p.organizacion_id = @org and lower(trim(r.referencia_doc)) = lower(@d) " +
            "and (@excluir::bigint is null or r.id <> @excluir::bigint) order by r.id limit 1",
            ("org", organizacionId), ("d", documento), ("excluir", excluirId));
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? new RegistroConDocumento(r.GetInt64(0), r.GetInt16(1), r.GetString(2)) : null;
    }

    // Un bloqueo por organización hasta el fin de la transacción: dos personas no pueden guardar la misma
    // factura a la vez (formulario o importación).
    public static async Task BloquearDocumentosAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long organizacionId)
    {
        await using var bloquear = conn.Comando(tx,
            "select pg_advisory_xact_lock(hashtext('registro_actividad.referencia_doc'), @org::int)",
            ("org", (int)organizacionId));
        await bloquear.ExecuteNonQueryAsync();
    }

    // Facturas de la lista que ya están registradas en la organización, por factura en minúsculas.
    public static async Task<Dictionary<string, RegistroConDocumento>> BuscarDocumentosAsync(NpgsqlConnection conn,
        NpgsqlTransaction tx, long organizacionId, IReadOnlyCollection<string> documentos)
    {
        var encontrados = new Dictionary<string, RegistroConDocumento>();
        if (documentos.Count == 0) return encontrados;
        await BloquearDocumentosAsync(conn, tx, organizacionId);
        await using var cmd = conn.Comando(tx,
            "select r.id, p.anio, r.referencia_doc, lower(trim(r.referencia_doc)) from registro_actividad r " +
            "join periodo_reporte p on p.id = r.periodo_id " +
            "where p.organizacion_id = @org and lower(trim(r.referencia_doc)) = any(@docs) order by r.id",
            ("org", organizacionId), ("docs", documentos.Select(d => d.ToLowerInvariant()).ToArray()));
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            encontrados.TryAdd(r.GetString(3), new RegistroConDocumento(r.GetInt64(0), r.GetInt16(1), r.GetString(2)));
        return encontrados;
    }

    public sealed record RegistroConDocumento(long Id, int AnioPeriodo, string Documento);

    // Muestra la factura tal como quedó registrada (puede diferir en mayúsculas de la que se intentó guardar).
    public static string MensajeDocumentoDuplicado(RegistroConDocumento existente) =>
        $"La factura «{existente.Documento}» ya está registrada (registro {existente.Id}, período {existente.AnioPeriodo}). " +
        "Cada factura se registra una sola vez: si tiene varias líneas, súmalas en un registro o edita el existente.";

    // Edita un registro de actividad de la organización indicada. Solo se permiten registros en borrador
    // o revisados y de períodos no bloqueados. El cálculo vigente queda anulado (hay que recalcular),
    // un registro revisado vuelve a borrador y el cambio se guarda en log_auditoria con el estado anterior y el nuevo.
    // Si la factura ya está en otro registro, devuelve DocumentoDuplicado y ese registro en Duplicado.
    public static async Task<(ResultadoEdicion Resultado, RegistroConDocumento? Duplicado)> EditarAsync(
        NpgsqlDataSource ds, long organizacionId, long usuarioId, long id, EdicionRegistro e)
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
            if (!await lector.ReadAsync()) return (ResultadoEdicion.NoExiste, null);
            estado = lector.GetString(0);
            bloqueado = lector.GetBoolean(1);
            antes = lector.GetString(2);
        }

        if (bloqueado) return (ResultadoEdicion.PeriodoBloqueado, null);
        if (estado is not ("borrador" or "revisado")) return (ResultadoEdicion.EstadoNoEditable, null);

        // La nueva instalación también debe pertenecer a la organización.
        await using (var instalacion = conn.Comando(tx,
            "select exists(select 1 from instalacion where id = @i and organizacion_id = @org)",
            ("i", e.InstalacionId), ("org", organizacionId)))
        {
            if (!(bool)(await instalacion.ExecuteScalarAsync())!) return (ResultadoEdicion.InstalacionInvalida, null);
        }

        if (e.ReferenciaDoc is not null
            && await BuscarDocumentoAsync(conn, tx, organizacionId, e.ReferenciaDoc, id) is { } duplicado)
            return (ResultadoEdicion.DocumentoDuplicado, duplicado);

        // Un registro revisado vuelve a borrador: la revisión era de los datos anteriores.
        await using (var actualizar = conn.Comando(tx,
            "update registro_actividad set instalacion_id = @i, categoria_id = @c, fecha_inicio = @fi, " +
            "fecha_fin = @ff, cantidad = @q, unidad = @u, referencia_doc = @d, estado = 'borrador' where id = @id",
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
        return (ResultadoEdicion.Actualizado, null);
    }

    // Elimina un registro de actividad de la organización indicada, con las mismas reglas que la edición
    // (período abierto, registro en borrador o revisado). Se borran también sus cálculos, así que el total del
    // período deja de incluirlo de inmediato; los demás registros no cambian. El historial guarda el registro
    // completo y la emisión que aportaba. Devuelve los kg CO2e que se descontaron del total (null si no tenía cálculo).
    public static async Task<(ResultadoEliminacion Resultado, decimal? KgDescontados)> EliminarAsync(
        NpgsqlDataSource ds, long organizacionId, long usuarioId, long id)
    {
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        string estado, antes;
        bool bloqueado;
        decimal? kg;
        await using (var leer = conn.Comando(tx,
            "select r.estado::text, p.bloqueado, to_jsonb(r)::text, " +
            "(select ce.kg_co2e from calculo_emision ce where ce.registro_id = r.id and ce.vigente) " +
            "from registro_actividad r join periodo_reporte p on p.id = r.periodo_id " +
            "where r.id = @id and p.organizacion_id = @org for update of r",
            ("id", id), ("org", organizacionId)))
        {
            await using var lector = await leer.ExecuteReaderAsync();
            if (!await lector.ReadAsync()) return (ResultadoEliminacion.NoExiste, null);
            estado = lector.GetString(0);
            bloqueado = lector.GetBoolean(1);
            antes = lector.GetString(2);
            kg = lector.IsDBNull(3) ? null : lector.GetDecimal(3);
        }

        if (bloqueado) return (ResultadoEliminacion.PeriodoBloqueado, null);
        if (estado is not ("borrador" or "revisado")) return (ResultadoEliminacion.EstadoNoEditable, null);

        // Las evidencias (archivos de respaldo) no se borran en cascada: si las hay, el registro se conserva.
        await using (var evidencias = conn.Comando(tx,
            "select exists(select 1 from evidencia where registro_id = @id)", ("id", id)))
        {
            if ((bool)(await evidencias.ExecuteScalarAsync())!) return (ResultadoEliminacion.TieneEvidencia, null);
        }

        await using (var calculos = conn.Comando(tx, "delete from calculo_emision where registro_id = @id", ("id", id)))
            await calculos.ExecuteNonQueryAsync();
        await using (var borrar = conn.Comando(tx, "delete from registro_actividad where id = @id", ("id", id)))
            await borrar.ExecuteNonQueryAsync();

        await using (var auditar = conn.Comando(tx,
            "insert into log_auditoria (usuario_id, entidad, entidad_id, accion, antes, despues) " +
            "values (@u, 'registro_actividad', @id, 'eliminar', @antes::jsonb || jsonb_build_object('emision_kg_co2e', @kg::numeric), null)",
            ("u", usuarioId), ("id", id), ("antes", antes), ("kg", kg)))
        {
            await auditar.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return (ResultadoEliminacion.Eliminado, kg);
    }
}

public enum ResultadoEliminacion { Eliminado, NoExiste, PeriodoBloqueado, EstadoNoEditable, TieneEvidencia }

public enum ResultadoTransicion { Cambiado, NoExiste, PeriodoBloqueado, TransicionInvalida }

public static class ServicioRevision
{
    // Cambia el estado de un registro según ReglasRevision. El cambio y su entrada en log_auditoria
    // (estado anterior, nuevo y motivo) se guardan en la misma transacción.
    // Devuelve también el estado actual, para explicar una transición inválida.
    public static async Task<(ResultadoTransicion Resultado, string? EstadoActual)> TransicionarAsync(
        NpgsqlDataSource ds, long organizacionId, long usuarioId, long id, string estadoNuevo, string? motivo)
    {
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        string estado;
        bool bloqueado;
        await using (var leer = conn.Comando(tx,
            "select r.estado::text, p.bloqueado " +
            "from registro_actividad r join periodo_reporte p on p.id = r.periodo_id " +
            "where r.id = @id and p.organizacion_id = @org for update of r",
            ("id", id), ("org", organizacionId)))
        {
            await using var lector = await leer.ExecuteReaderAsync();
            if (!await lector.ReadAsync()) return (ResultadoTransicion.NoExiste, null);
            estado = lector.GetString(0);
            bloqueado = lector.GetBoolean(1);
        }

        if (bloqueado) return (ResultadoTransicion.PeriodoBloqueado, estado);
        var accion = ReglasRevision.Accion(estado, estadoNuevo);
        if (accion is null) return (ResultadoTransicion.TransicionInvalida, estado);

        await using (var actualizar = conn.Comando(tx,
            "update registro_actividad set estado = @e::estado_registro where id = @id",
            ("e", estadoNuevo), ("id", id)))
        {
            await actualizar.ExecuteNonQueryAsync();
        }

        await using (var auditar = conn.Comando(tx,
            "insert into log_auditoria (usuario_id, entidad, entidad_id, accion, antes, despues) " +
            "values (@u, 'registro_actividad', @id, @a, jsonb_build_object('estado', @antes::text), " +
            "jsonb_strip_nulls(jsonb_build_object('estado', @nuevo::text, 'motivo', @m::text)))",
            ("u", usuarioId), ("id", id), ("a", accion), ("antes", estado), ("nuevo", estadoNuevo), ("m", motivo)))
        {
            await auditar.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return (ResultadoTransicion.Cambiado, estadoNuevo);
    }
}
