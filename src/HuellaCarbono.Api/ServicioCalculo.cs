using HuellaCarbono.Motor;
using Npgsql;

namespace HuellaCarbono.Api;

public static class ServicioCalculo
{
    // El período debe pertenecer a organizacionId (lo verifica quien llama). El cálculo queda en el historial
    // (entidad periodo, acción calcular) con el resumen, en la misma transacción que los cálculos.
    public static async Task<ResumenCalculo> CalcularPeriodoAsync(NpgsqlDataSource ds, long periodoId, long organizacionId,
        long usuarioId)
    {
        var factores = await CargarFactoresAsync(ds, organizacionId);
        var registros = await CargarRegistrosAsync(ds, periodoId);

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        // los calculos anteriores del periodo quedan como no vigentes
        await using (var anular = new NpgsqlCommand(
            "update calculo_emision set vigente = false " +
            "where vigente and registro_id in (select id from registro_actividad where periodo_id = @p)",
            conn, tx))
        {
            anular.Parameters.AddWithValue("p", periodoId);
            await anular.ExecuteNonQueryAsync();
        }

        var calculados = 0;
        var sinFactor = new List<long>();
        var errores = new List<ErrorRegistro>();

        foreach (var (registro, region) in registros)
        {
            var factor = MotorCalculo.SeleccionarFactor(factores, registro, region);
            if (factor is null)
            {
                sinFactor.Add(registro.Id);
                continue;
            }

            // Alcance 2: siempre metodo basado en ubicacion
            MetodoAlcance2? metodo = registro.Alcance == "2" ? MetodoAlcance2.Ubicacion : null;

            Resultado resultado;
            try
            {
                resultado = MotorCalculo.Calcular(registro, factor, metodo);
            }
            catch (Exception ex) when (ex is ErrorCalculoException or ErrorUnidadException)
            {
                errores.Add(new ErrorRegistro(registro.Id, ex.Message));
                continue;
            }

            await using var insertar = new NpgsqlCommand(
                "insert into calculo_emision (registro_id, factor_id, metodo_alcance2, cantidad_normalizada, kg_co2e) " +
                "values (@r, @f, @m::metodo_alcance2, @c, @k)",
                conn, tx);
            insertar.Parameters.AddWithValue("r", resultado.RegistroId);
            insertar.Parameters.AddWithValue("f", resultado.FactorId);
            insertar.Parameters.AddWithValue("m", (object?)resultado.MetodoAlcance2?.ToString().ToLowerInvariant() ?? DBNull.Value);
            insertar.Parameters.AddWithValue("c", resultado.CantidadNormalizada);
            insertar.Parameters.AddWithValue("k", resultado.KgCo2e);
            await insertar.ExecuteNonQueryAsync();
            calculados++;
        }

        // Total redondeado una sola vez, como /dashboard/resumen y las exportaciones, para que todos coincidan.
        await using (var auditar = new NpgsqlCommand(
            "insert into log_auditoria (usuario_id, entidad, entidad_id, accion, antes, despues) " +
            "select @u, 'periodo', @p, 'calcular', null, jsonb_build_object(" +
            "'calculados', @calculados, 'sin_factor', @sinFactor, 'errores', @errores, " +
            "'total_tco2e', coalesce(round(sum(ce.kg_co2e) / 1000, 3), 0)) " +
            "from calculo_emision ce join registro_actividad r on r.id = ce.registro_id " +
            "where ce.vigente and r.periodo_id = @p",
            conn, tx))
        {
            auditar.Parameters.AddWithValue("u", usuarioId);
            auditar.Parameters.AddWithValue("p", periodoId);
            auditar.Parameters.AddWithValue("calculados", calculados);
            auditar.Parameters.AddWithValue("sinFactor", sinFactor.Count);
            auditar.Parameters.AddWithValue("errores", errores.Count);
            await auditar.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return new ResumenCalculo(calculados, sinFactor, errores);
    }

    // Factores que puede usar una organización: el catálogo común más los propios. Nunca los de otra
    // organización. Es una lista pequeña: se carga entera.
    public static async Task<List<Factor>> CargarFactoresAsync(NpgsqlDataSource ds, long organizacionId)
    {
        await using var cmd = ds.CreateCommand(
            "select id, categoria_id, unidad_actividad, kg_co2e, vigente_desde, vigente_hasta, " +
            "region, kg_co2, kg_ch4, kg_n2o, organizacion_id from factor_emision " +
            "where organizacion_id is null or organizacion_id = @org");
        cmd.Parameters.AddWithValue("org", organizacionId);
        await using var r = await cmd.ExecuteReaderAsync();
        var lista = new List<Factor>();
        while (await r.ReadAsync())
        {
            lista.Add(new Factor(
                Id: r.GetInt64(0),
                CategoriaId: r.GetInt16(1),
                UnidadActividad: r.GetString(2),
                KgCo2e: r.GetDecimal(3),
                VigenteDesde: r.GetFieldValue<DateOnly>(4),
                VigenteHasta: r.IsDBNull(5) ? null : r.GetFieldValue<DateOnly>(5),
                Region: r.IsDBNull(6) ? null : r.GetString(6),
                KgCo2: r.GetDecimal(7),
                KgCh4: r.GetDecimal(8),
                KgN2o: r.GetDecimal(9),
                OrganizacionId: r.IsDBNull(10) ? null : r.GetInt64(10)));
        }
        return lista;
    }

    private static async Task<List<(Registro Registro, string? Region)>> CargarRegistrosAsync(NpgsqlDataSource ds, long periodoId)
    {
        await using var cmd = ds.CreateCommand(
            "select r.id, r.categoria_id, c.alcance::text, r.cantidad, r.unidad, r.fecha_inicio, i.region " +
            "from registro_actividad r " +
            "join categoria_emision c on c.id = r.categoria_id " +
            "join instalacion i on i.id = r.instalacion_id " +
            "where r.periodo_id = @p order by r.id");
        cmd.Parameters.AddWithValue("p", periodoId);
        await using var r = await cmd.ExecuteReaderAsync();
        var lista = new List<(Registro, string?)>();
        while (await r.ReadAsync())
        {
            var registro = new Registro(
                Id: r.GetInt64(0),
                CategoriaId: r.GetInt16(1),
                Alcance: r.GetString(2),
                Cantidad: r.GetDecimal(3),
                Unidad: r.GetString(4),
                FechaInicio: r.GetFieldValue<DateOnly>(5));
            lista.Add((registro, r.IsDBNull(6) ? null : r.GetString(6)));
        }
        return lista;
    }
}
