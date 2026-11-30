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

        var filas = new List<FilaInforme>();
        await using (var cmd = ds.Comando(
            "select r.id, c.alcance::text, c.nombre, i.nombre, r.fecha_inicio, r.fecha_fin, r.cantidad, r.unidad, " +
            "r.referencia_doc, r.estado::text, ce.kg_co2e " +
            "from registro_actividad r " +
            "join instalacion i on i.id = r.instalacion_id and i.organizacion_id = @org " +
            "join categoria_emision c on c.id = r.categoria_id " +
            "left join calculo_emision ce on ce.registro_id = r.id and ce.vigente " +
            "where r.periodo_id = @p order by c.alcance, r.fecha_inicio, r.id",
            ("p", periodoId), ("org", organizacionId)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                filas.Add(new FilaInforme(
                    r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3),
                    r.GetFieldValue<DateOnly>(4), r.GetFieldValue<DateOnly>(5), r.GetDecimal(6), r.GetString(7),
                    r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9),
                    r.IsDBNull(10) ? null : r.GetDecimal(10)));
            }
        }

        return new InformeInventario(organizacion, anio, bloqueado, DateTimeOffset.UtcNow, filas);
    }
}
