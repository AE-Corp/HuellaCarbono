using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using HuellaCarbono.Motor;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

public sealed record DatosCierre(bool AceptarAdvertencias);
public sealed record DatosReapertura(string? Motivo);

// Cierre y reapertura de un período (solo administradores). Un período cerrado (bloqueado) no admite
// registros nuevos, ediciones ni cálculos. Ambas acciones quedan en el historial de cambios.
public static class CierrePeriodoEndpoints
{
    // Situaciones que conviene revisar antes de cerrar. No impiden el cierre, pero hay que aceptarlas.
    public sealed record Diagnostico(int Registros, int SinCalcular, int SinFactor, decimal TotalTCo2e)
    {
        public IReadOnlyList<string> Advertencias
        {
            get
            {
                var lista = new List<string>();
                if (Registros == 0)
                    lista.Add("El período no tiene registros de actividad: se cerrará con un total de cero.");
                var calculables = SinCalcular - SinFactor;
                if (calculables > 0)
                    lista.Add(calculables == 1
                        ? "1 registro está sin calcular: no se incluirá en el total."
                        : $"{calculables} registros están sin calcular: no se incluirán en el total.");
                if (SinFactor > 0)
                    lista.Add(SinFactor == 1
                        ? "1 registro no tiene factor de emisión aplicable y no podrá incluirse en el total."
                        : $"{SinFactor} registros no tienen factor de emisión aplicable y no podrán incluirse en el total.");
                return lista;
            }
        }
    }

    public static void MapCierrePeriodo(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/periodos/{id:long}").RequireAuthorization("Admin");
        g.MapGet("/cierre", VerDiagnostico);
        g.MapPost("/cerrar", Cerrar);
        g.MapPost("/reabrir", Reabrir).AddEndpointFilter<HuellaCarbono.Api.Facturas.ReintentarFacturasFiltro>();
    }

    private static async Task<IResult> VerDiagnostico(long id, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var org = user.Usuario().OrganizacionId;
        var bloqueado = await BloqueadoAsync(ds, id, org);
        if (bloqueado is null) return Resp.Error(404, "no_existe", "El período no existe.");
        var d = await DiagnosticarAsync(ds, id, org);
        return Results.Ok(new
        {
            bloqueado,
            d.Registros,
            d.SinCalcular,
            d.SinFactor,
            totalTCo2e = d.TotalTCo2e,
            advertencias = d.Advertencias,
        });
    }

    private static async Task<IResult> Cerrar(long id, DatosCierre datos, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        var bloqueado = await BloqueadoAsync(ds, id, u.OrganizacionId);
        if (bloqueado is null) return Resp.Error(404, "no_existe", "El período no existe.");
        if (bloqueado == true) return Resp.Error(409, "periodo_bloqueado", "El período ya está cerrado.");

        var d = await DiagnosticarAsync(ds, id, u.OrganizacionId);
        if (d.Advertencias.Count > 0 && !datos.AceptarAdvertencias)
            return Results.Json(new
            {
                codigo = "advertencias",
                mensaje = "Revisa las advertencias antes de cerrar el período.",
                advertencias = d.Advertencias,
            }, statusCode: 409);

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        // "and not bloqueado": si otra persona lo cerró recién, no se registra un segundo cierre.
        await using (var cmd = conn.Comando(tx,
            "update periodo_reporte set bloqueado = true where id = @id and organizacion_id = @o and not bloqueado",
            ("id", id), ("o", u.OrganizacionId)))
        {
            if (await cmd.ExecuteNonQueryAsync() == 0)
                return Resp.Error(409, "periodo_bloqueado", "El período ya está cerrado.");
        }

        await Db.AuditarAsync(conn, tx, u.Id, "periodo", id, "bloquear",
            JsonSerializer.Serialize(new { bloqueado = false }),
            JsonSerializer.Serialize(new
            {
                bloqueado = true,
                registros = d.Registros,
                sin_calcular = d.SinCalcular,
                sin_factor = d.SinFactor,
                total_tco2e = d.TotalTCo2e,
            }));
        await tx.CommitAsync();
        return Results.Ok(new { bloqueado = true });
    }

    private static async Task<IResult> Reabrir(long id, DatosReapertura datos, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var error = Validaciones.ErrorTexto(datos.Motivo, "El motivo", 5, 500);
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);

        var u = user.Usuario();
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var cmd = conn.Comando(tx,
            "update periodo_reporte set bloqueado = false where id = @id and organizacion_id = @o and bloqueado",
            ("id", id), ("o", u.OrganizacionId)))
        {
            if (await cmd.ExecuteNonQueryAsync() == 0)
                return await BloqueadoAsync(ds, id, u.OrganizacionId) is null
                    ? Resp.Error(404, "no_existe", "El período no existe.")
                    : Resp.Error(409, "periodo_abierto", "El período ya está abierto.");
        }

        await Db.AuditarAsync(conn, tx, u.Id, "periodo", id, "reabrir",
            JsonSerializer.Serialize(new { bloqueado = true }),
            JsonSerializer.Serialize(new { bloqueado = false, motivo = datos.Motivo!.Trim() }));
        await tx.CommitAsync();
        return Results.Ok(new { bloqueado = false });
    }

    // null si el período no existe o es de otra organización.
    private static async Task<bool?> BloqueadoAsync(NpgsqlDataSource ds, long id, long org)
    {
        await using var cmd = ds.Comando(
            "select bloqueado from periodo_reporte where id = @id and organizacion_id = @o", ("id", id), ("o", org));
        return await cmd.ExecuteScalarAsync() as bool?;
    }

    // Cuenta los registros, los que no tienen cálculo vigente y, de esos, los que tampoco encontrarían
    // factor al calcular (mismas reglas que el cálculo: categoría, región de la instalación, fecha y unidad).
    public static async Task<Diagnostico> DiagnosticarAsync(NpgsqlDataSource ds, long periodoId, long org)
    {
        var factores = await ServicioCalculo.CargarFactoresAsync(ds, org);
        await using var cmd = ds.Comando(
            "select r.id, r.categoria_id, c.alcance::text, r.cantidad, r.unidad, r.fecha_inicio, i.region, ce.kg_co2e " +
            "from registro_actividad r " +
            "join periodo_reporte p on p.id = r.periodo_id and p.organizacion_id = @o " +
            "join categoria_emision c on c.id = r.categoria_id " +
            "join instalacion i on i.id = r.instalacion_id " +
            "left join calculo_emision ce on ce.registro_id = r.id and ce.vigente " +
            "where r.periodo_id = @p",
            ("p", periodoId), ("o", org));
        await using var r = await cmd.ExecuteReaderAsync();
        int registros = 0, sinCalcular = 0, sinFactor = 0;
        var kg = 0m;
        while (await r.ReadAsync())
        {
            registros++;
            if (!r.IsDBNull(7))
            {
                kg += r.GetDecimal(7);
                continue;
            }
            sinCalcular++;
            var registro = new Registro(r.GetInt64(0), r.GetInt16(1), r.GetString(2), r.GetDecimal(3),
                r.GetString(4), r.GetFieldValue<DateOnly>(5));
            if (MotorCalculo.SeleccionarFactor(factores, registro, r.IsDBNull(6) ? null : r.GetString(6)) is null)
                sinFactor++;
        }
        return new Diagnostico(registros, sinCalcular, sinFactor, Math.Round(kg / 1000m, 3));
    }
}
