using System.Security.Claims;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

// «¿De dónde sale?»: el factor y la fuente que usó el cálculo vigente de un registro, para que cualquier
// cifra se pueda verificar contra el documento oficial. Lo pueden ver todos los roles de la organización.
public static class TrazabilidadEndpoints
{
    public static void MapTrazabilidad(this RouteGroupBuilder api)
    {
        api.MapGet("/registros/{id:long}/trazabilidad", Ver).RequireAuthorization("Sesion");
    }

    private static async Task<IResult> Ver(long id, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        await using var cmd = ds.Comando(
            "select r.id, r.cantidad, r.unidad, " +
            "ce.cantidad_normalizada, ce.kg_co2e, ce.calculado_en, ce.metodo_alcance2::text, " +
            "f.id, f.descripcion, f.region, f.unidad_actividad, f.kg_co2e, f.vigente_desde, f.vigente_hasta, " +
            "f.organizacion_id is not null, ff.nombre, ff.anio, ff.version, ff.url " +
            "from registro_actividad r " +
            "join periodo_reporte p on p.id = r.periodo_id and p.organizacion_id = @org " +
            "left join calculo_emision ce on ce.registro_id = r.id and ce.vigente " +
            "left join factor_emision f on f.id = ce.factor_id " +
            "left join fuente_factor ff on ff.id = f.fuente_id " +
            "where r.id = @id",
            ("id", id), ("org", user.Usuario().OrganizacionId));
        await using var r = await cmd.ExecuteReaderAsync();
        // Un registro de otra organización responde igual que uno inexistente.
        if (!await r.ReadAsync())
            return Resp.Error(404, "registro_no_encontrado", "No se encontró el registro.");

        var registro = new { id = r.GetInt64(0), cantidad = r.GetDecimal(1), unidad = r.GetString(2) };
        if (r.IsDBNull(3))
            return Results.Ok(new { registro, calculo = (object?)null, factor = (object?)null, fuente = (object?)null });

        var propio = r.GetBoolean(14);
        var url = r.IsDBNull(18) ? null : r.GetString(18);
        return Results.Ok(new
        {
            registro,
            calculo = new
            {
                cantidadNormalizada = r.GetDecimal(3),
                kgCo2e = r.GetDecimal(4),
                calculadoEn = r.GetDateTime(5),
                metodoAlcance2 = r.IsDBNull(6) ? null : r.GetString(6),
            },
            factor = new
            {
                id = r.GetInt64(7),
                descripcion = r.GetString(8),
                region = r.IsDBNull(9) ? null : r.GetString(9),
                unidad = r.GetString(10),
                kgCo2e = r.GetDecimal(11),
                vigenteDesde = r.GetFieldValue<DateOnly>(12),
                vigenteHasta = r.IsDBNull(13) ? (DateOnly?)null : r.GetFieldValue<DateOnly>(13),
                propio,
            },
            fuente = new
            {
                nombre = r.GetString(15),
                anio = (int)r.GetInt16(16),
                version = r.GetString(17),
                url,
                // Un factor del catálogo común sin enlace a un documento oficial (p. ej. los valores de Perú
                // entregados por el usuario) no se puede verificar. Los propios los declara la organización.
                sinVerificar = !propio && url is null,
            },
        });
    }
}
