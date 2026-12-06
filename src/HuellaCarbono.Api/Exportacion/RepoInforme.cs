using HuellaCarbono.Api.Datos;
using Npgsql;

namespace HuellaCarbono.Api.Exportacion;

public static class RepoInforme
{
    // Carga el período con sus registros y la emisión vigente. Devuelve null si el período no es de la organización.
    public static async Task<InformeInventario?> CargarAsync(NpgsqlDataSource ds, long organizacionId, long periodoId)
    {
        string organizacion;
        int anio;
        bool bloqueado;
        await using (var cab = ds.Comando(
            "select o.nombre, p.anio, p.bloqueado from periodo_reporte p join organizacion o on o.id = p.organizacion_id " +
            "where p.id = @p and p.organizacion_id = @org",
            ("p", periodoId), ("org", organizacionId)))
        {
            await using var r = await cab.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return null;
            organizacion = r.GetString(0);
            anio = r.GetInt16(1);
            bloqueado = r.GetBoolean(2);
        }

        // Fecha del último cierre, según el historial de cambios.
        DateTimeOffset? cerradoEn = null;
        if (bloqueado)
        {
            await using var cierre = ds.Comando(
                "select max(creado_en) from log_auditoria where entidad = 'periodo' and entidad_id = @p and accion = 'bloquear'",
                ("p", periodoId));
            if (await cierre.ExecuteScalarAsync() is DateTime fecha)
                cerradoEn = new DateTimeOffset(DateTime.SpecifyKind(fecha, DateTimeKind.Utc));
        }

        var filas = new List<FilaInforme>();
        await using (var cmd = ds.Comando(
            "select r.id, c.alcance::text, c.nombre, i.nombre, r.fecha_inicio, r.fecha_fin, r.cantidad, r.unidad, " +
            "r.referencia_doc, r.estado::text, ce.kg_co2e, " +
            "f.descripcion, f.kg_co2e, f.unidad_actividad, f.organizacion_id is not null, " +
            "ff.id, ff.nombre, ff.anio, ff.version, ff.url, " +
            "(select count(*) from evidencia ev where ev.registro_id = r.id)::int " +
            "from registro_actividad r " +
            "join instalacion i on i.id = r.instalacion_id and i.organizacion_id = @org " +
            "join categoria_emision c on c.id = r.categoria_id " +
            "left join calculo_emision ce on ce.registro_id = r.id and ce.vigente " +
            "left join factor_emision f on f.id = ce.factor_id " +
            "left join fuente_factor ff on ff.id = f.fuente_id " +
            "where r.periodo_id = @p order by c.alcance, r.fecha_inicio, r.id",
            ("p", periodoId), ("org", organizacionId)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            // Una misma fuente se comparte entre filas (el informe las agrupa por Id).
            var fuentes = new Dictionary<int, FuenteInforme>();
            while (await r.ReadAsync())
            {
                FactorInforme? factor = null;
                if (!r.IsDBNull(11))
                {
                    var idFuente = (int)r.GetInt16(15);
                    if (!fuentes.TryGetValue(idFuente, out var fuente))
                        fuentes[idFuente] = fuente = new FuenteInforme(idFuente, r.GetString(16), r.GetInt16(17),
                            r.GetString(18), r.IsDBNull(19) ? null : r.GetString(19));
                    factor = new FactorInforme(r.GetString(11), r.GetDecimal(12), r.GetString(13), r.GetBoolean(14), fuente);
                }
                filas.Add(new FilaInforme(
                    r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3),
                    r.GetFieldValue<DateOnly>(4), r.GetFieldValue<DateOnly>(5), r.GetDecimal(6), r.GetString(7),
                    r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9),
                    r.IsDBNull(10) ? null : r.GetDecimal(10), factor, r.GetInt32(20)));
            }
        }

        return new InformeInventario(organizacion, anio, bloqueado, DateTimeOffset.UtcNow, filas, cerradoEn);
    }
}
