using System.Security.Claims;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

// Paneles del período: total por alcance, por instalación, por categoría y serie mensual. Solo cuentan los
// cálculos vigentes. Todos los roles pueden verlos.
//
// Redondeo: la base suma los kg sin redondear; cada cifra se redondea a 3 decimales de tonelada una sola vez,
// al final. Así el total coincide con Excel, PDF e Historial (antes se sumaban los alcances ya redondeados y
// podía diferir en 0,001 t). Las partes redondeadas pueden no sumar exactamente el total.
public static class DashboardEndpoints
{
    private static readonly string[] Alcances = ["1", "2", "3"];

    public static void MapDashboard(this RouteGroupBuilder api)
    {
        var lectura = api.MapGroup("/dashboard").RequireAuthorization("Sesion");
        lectura.MapGet("/resumen", Resumen);
        lectura.MapGet("/por-instalacion", PorInstalacion);
        lectura.MapGet("/por-categoria", PorCategoria);
        lectura.MapGet("/serie-mensual", SerieMensual);
        lectura.MapGet("/vs-anio-base", VsAnioBase);
    }

    public static decimal Toneladas(decimal kg) => Math.Round(kg / 1000m, 3, MidpointRounding.AwayFromZero);

    private static object PorAlcance(IReadOnlyDictionary<string, decimal> kg) =>
        Alcances.Select(a => new { alcance = a, tCo2e = Toneladas(kg.GetValueOrDefault(a)) }).ToList();

    // Período de la organización; null si no existe o es de otra (responde igual: 404).
    private static async Task<int?> AnioPeriodoAsync(NpgsqlDataSource ds, long organizacionId, long periodo)
    {
        await using var cmd = ds.Comando("select anio from periodo_reporte where id = @p and organizacion_id = @org",
            ("p", periodo), ("org", organizacionId));
        return await cmd.ExecuteScalarAsync() is short anio ? anio : null;
    }

    private sealed class GrupoInstalacion(string nombre)
    {
        public string Nombre { get; } = nombre;
        public int Registros { get; set; }
        public Dictionary<string, decimal> KgPorAlcance { get; } = [];
        public decimal Kg => KgPorAlcance.Values.Sum();
    }

    private static IResult PeriodoNoExiste() => Resp.Error(404, "no_existe", "El período no existe");

    private const string DesdeCalculos =
        "from calculo_emision ce " +
        "join registro_actividad r on r.id = ce.registro_id " +
        "join periodo_reporte p on p.id = r.periodo_id and p.organizacion_id = @org " +
        "join categoria_emision c on c.id = r.categoria_id ";

    private static async Task<IResult> Resumen(long periodo, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        await using var cmd = ds.Comando(
            "select c.alcance::text, sum(ce.kg_co2e) " + DesdeCalculos +
            "where ce.vigente and r.periodo_id = @p group by c.alcance order by 1",
            ("p", periodo), ("org", user.Usuario().OrganizacionId));
        await using var r = await cmd.ExecuteReaderAsync();
        var porAlcance = new List<object>();
        var kgTotal = 0m;
        while (await r.ReadAsync())
        {
            var kg = r.GetDecimal(1);
            kgTotal += kg;
            porAlcance.Add(new { alcance = r.GetString(0), tCo2e = Toneladas(kg) });
        }
        return Results.Ok(new { periodoId = periodo, totalTCo2e = Toneladas(kgTotal), porAlcance });
    }

    private static async Task<IResult> PorInstalacion(long periodo, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var org = user.Usuario().OrganizacionId;
        if (await AnioPeriodoAsync(ds, org, periodo) is null) return PeriodoNoExiste();

        await using var cmd = ds.Comando(
            "select i.id, i.nombre, c.alcance::text, count(*)::int, sum(ce.kg_co2e) " + DesdeCalculos +
            "join instalacion i on i.id = r.instalacion_id " +
            "where ce.vigente and r.periodo_id = @p group by i.id, i.nombre, c.alcance",
            ("p", periodo), ("org", org));
        await using var r = await cmd.ExecuteReaderAsync();
        var grupos = new Dictionary<long, GrupoInstalacion>();
        var kgTotal = 0m;
        while (await r.ReadAsync())
        {
            var id = r.GetInt64(0);
            if (!grupos.TryGetValue(id, out var g)) grupos[id] = g = new GrupoInstalacion(r.GetString(1));
            var kg = r.GetDecimal(4);
            g.KgPorAlcance[r.GetString(2)] = kg;
            g.Registros += r.GetInt32(3);
            kgTotal += kg;
        }

        var instalaciones = grupos
            .OrderByDescending(x => x.Value.Kg).ThenBy(x => x.Value.Nombre, StringComparer.CurrentCulture)
            .Select(x => new
            {
                instalacionId = x.Key,
                nombre = x.Value.Nombre,
                registros = x.Value.Registros,
                tCo2e = Toneladas(x.Value.Kg),
                porAlcance = PorAlcance(x.Value.KgPorAlcance),
            })
            .ToList();
        return Results.Ok(new { periodoId = periodo, totalTCo2e = Toneladas(kgTotal), instalaciones });
    }

    private static async Task<IResult> PorCategoria(long periodo, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var org = user.Usuario().OrganizacionId;
        if (await AnioPeriodoAsync(ds, org, periodo) is null) return PeriodoNoExiste();

        await using var cmd = ds.Comando(
            "select c.id, c.codigo, c.nombre, c.alcance::text, count(*)::int, sum(ce.kg_co2e) " + DesdeCalculos +
            "where ce.vigente and r.periodo_id = @p group by c.id order by sum(ce.kg_co2e) desc, c.codigo",
            ("p", periodo), ("org", org));
        await using var r = await cmd.ExecuteReaderAsync();
        var categorias = new List<object>();
        var kgTotal = 0m;
        while (await r.ReadAsync())
        {
            var kg = r.GetDecimal(5);
            kgTotal += kg;
            categorias.Add(new
            {
                categoriaId = (int)r.GetInt16(0),
                codigo = r.GetString(1),
                nombre = r.GetString(2),
                alcance = r.GetString(3),
                registros = r.GetInt32(4),
                tCo2e = Toneladas(kg),
            });
        }
        return Results.Ok(new { periodoId = periodo, totalTCo2e = Toneladas(kgTotal), categorias });
    }

    private static async Task<Dictionary<string, decimal>> KgPorAlcanceAsync(NpgsqlDataSource ds, long organizacionId, long periodo)
    {
        await using var cmd = ds.Comando(
            "select c.alcance::text, sum(ce.kg_co2e) " + DesdeCalculos +
            "where ce.vigente and r.periodo_id = @p group by c.alcance",
            ("p", periodo), ("org", organizacionId));
        await using var r = await cmd.ExecuteReaderAsync();
        var kg = new Dictionary<string, decimal>();
        while (await r.ReadAsync()) kg[r.GetString(0)] = r.GetDecimal(1);
        return kg;
    }

    private static decimal Kg(IReadOnlyDictionary<string, decimal> kg, string? alcance) =>
        alcance is null ? kg.Values.Sum() : kg.GetValueOrDefault(alcance);

    // Variación como fracción (−0,125 = 12,5 % menos); null si no hay con qué comparar.
    private static decimal? Variacion(decimal actual, decimal @base) =>
        @base == 0 ? null : Math.Round((actual - @base) / @base, 4, MidpointRounding.AwayFromZero);

    private static object Totales(IReadOnlyDictionary<string, decimal> kg) =>
        new { totalTCo2e = Toneladas(kg.Values.Sum()), porAlcance = PorAlcance(kg) };

    // Comparación del período con el año base y avance de cada meta según la trayectoria lineal (ReglasMetas).
    // Todo se compara en kg sin redondear; las cifras en t se redondean al responder.
    private static async Task<IResult> VsAnioBase(long periodo, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var org = user.Usuario().OrganizacionId;
        if (await AnioPeriodoAsync(ds, org, periodo) is not { } anio) return PeriodoNoExiste();

        var actual = await KgPorAlcanceAsync(ds, org, periodo);
        var (anioBase, metas) = await MetasEndpoints.CargarAsync(ds, org);
        if (anioBase is null)
            return Results.Ok(new { periodoId = periodo, anio, anioBase, @base = (object?)null, actual = Totales(actual),
                variacion = (object?)null, metas = Array.Empty<object>() });

        long? periodoBase;
        await using (var cmd = ds.Comando("select id from periodo_reporte where organizacion_id = @o and anio = @a",
            ("o", org), ("a", (short)anioBase.Value)))
            periodoBase = await cmd.ExecuteScalarAsync() as long?;
        var @base = periodoBase is { } pb ? await KgPorAlcanceAsync(ds, org, pb) : [];

        return Results.Ok(new
        {
            periodoId = periodo,
            anio,
            anioBase,
            periodoBaseId = periodoBase,
            @base = Totales(@base),
            actual = Totales(actual),
            variacion = new
            {
                total = Variacion(Kg(actual, null), Kg(@base, null)),
                porAlcance = Alcances.Select(a => new { alcance = a, fraccion = Variacion(Kg(actual, a), Kg(@base, a)) }).ToList(),
            },
            metas = metas.Select(m =>
            {
                var b = Kg(@base, m.Alcance);
                var a = Kg(actual, m.Alcance);
                var esperado = b == 0 ? null : ReglasMetas.Esperado(b, anioBase.Value, m.AnioObjetivo, m.Porcentaje, anio);
                return new
                {
                    m.Id,
                    m.Alcance,
                    m.AnioObjetivo,
                    m.Porcentaje,
                    baseTCo2e = Toneladas(b),
                    objetivoTCo2e = Toneladas(b * (1 - m.Porcentaje / 100m)),
                    esperadoTCo2e = esperado is { } e ? Toneladas(e) : (decimal?)null,
                    actualTCo2e = Toneladas(a),
                    // Fracción reducida respecto al año base (negativa si las emisiones subieron).
                    reduccion = b == 0 ? (decimal?)null : Math.Round((b - a) / b, 4, MidpointRounding.AwayFromZero),
                    // null: no se puede evaluar (año anterior al base o año base sin emisiones calculadas).
                    enCamino = esperado is { } x ? a <= x : (bool?)null,
                };
            }).ToList(),
        });
    }

    // Cada registro se reparte entre los meses que cubre, en proporción a los días: una factura del 15/01 al
    // 14/02 aporta 17/31 a enero y 14/31 a febrero. Siempre vienen los 12 meses del año del período (en cero si
    // no hay datos); si un registro cae fuera del año, ese mes también aparece, para que la serie sume el total.
    private static async Task<IResult> SerieMensual(long periodo, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var org = user.Usuario().OrganizacionId;
        if (await AnioPeriodoAsync(ds, org, periodo) is not { } anio) return PeriodoNoExiste();

        await using var cmd = ds.Comando(
            "select to_char(m.mes, 'YYYY-MM'), c.alcance::text, " +
            "sum(ce.kg_co2e * (least(r.fecha_fin, (m.mes + interval '1 month')::date - 1) " +
            "  - greatest(r.fecha_inicio, m.mes::date) + 1) / (r.fecha_fin - r.fecha_inicio + 1)) " +
            DesdeCalculos +
            "cross join lateral generate_series(date_trunc('month', r.fecha_inicio::timestamp), " +
            "  r.fecha_fin::timestamp, interval '1 month') as m(mes) " +
            "where ce.vigente and r.periodo_id = @p group by 1, 2",
            ("p", periodo), ("org", org));
        await using var r = await cmd.ExecuteReaderAsync();
        var meses = new SortedDictionary<string, Dictionary<string, decimal>>(StringComparer.Ordinal);
        for (var m = 1; m <= 12; m++) meses[$"{anio:D4}-{m:D2}"] = [];
        var kgTotal = 0m;
        while (await r.ReadAsync())
        {
            var mes = r.GetString(0);
            if (!meses.TryGetValue(mes, out var kg)) meses[mes] = kg = [];
            var valor = r.GetDecimal(2);
            kg[r.GetString(1)] = valor;
            kgTotal += valor;
        }

        return Results.Ok(new
        {
            periodoId = periodo,
            anio,
            totalTCo2e = Toneladas(kgTotal),
            meses = meses.Select(x => new
            {
                mes = x.Key,
                tCo2e = Toneladas(x.Value.Values.Sum()),
                porAlcance = PorAlcance(x.Value),
            }).ToList(),
        });
    }
}
