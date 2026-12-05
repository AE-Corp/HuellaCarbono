using HuellaCarbono.Api.Facturas;
using Npgsql;

namespace HuellaCarbono.Api.Datos;

// Carga todo lo que necesita MotorAsignacion para una organización. Lo usan /reglas/probar y, más adelante,
// el procesamiento automático de facturas.
public static class RepoReglas
{
    public static async Task<ContextoAsignacion> CargarContextoAsync(NpgsqlDataSource ds, long organizacionId)
    {
        var proveedores = new List<ReglaProveedor>();
        await using (var cmd = ds.Comando(
            "select id, rut_emisor, nombre, item_contiene, categoria_id, unidad, instalacion_id " +
            "from regla_proveedor where organizacion_id = @o", ("o", organizacionId)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                proveedores.Add(new ReglaProveedor(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                    r.GetString(3), r.GetInt16(4), r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetInt64(6)));
        }

        var instalacionesRegla = new List<ReglaInstalacion>();
        await using (var cmd = ds.Comando(
            "select id, campo, valor, rut_emisor, instalacion_id from regla_instalacion where organizacion_id = @o",
            ("o", organizacionId)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                instalacionesRegla.Add(new ReglaInstalacion(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4)));
        }

        var instalaciones = new List<InstalacionAsignable>();
        await using (var cmd = ds.Comando(
            "select id, nombre, region from instalacion where organizacion_id = @o order by id", ("o", organizacionId)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                instalaciones.Add(new InstalacionAsignable(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)));
        }

        var factores = await ServicioCalculo.CargarFactoresAsync(ds, organizacionId);
        return new ContextoAsignacion(proveedores, instalacionesRegla, instalaciones, factores);
    }
}
