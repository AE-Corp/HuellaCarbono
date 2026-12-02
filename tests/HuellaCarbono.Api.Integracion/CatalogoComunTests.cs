using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace HuellaCarbono.Api.Integracion;

// Mantenimiento del catálogo común con las funciones de db/11_mantenimiento_catalogo.sql.
// Cada prueba crea su propio factor común (región única) para no interferir con las demás.
[Collection(ColeccionApi.Nombre)]
public class CatalogoComunTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio);
    private sealed record RegistroLeido(long Id, decimal? KgCo2e);
    private sealed record Factor(long Id, decimal KgCo2e, string? VigenteHasta, bool Propio, string? Region);

    private static int Anio => DateTime.UtcNow.Year;

    private static async Task<object?> EscalarAsync(NpgsqlConnection c, string sql, params (string, object?)[] ps)
    {
        await using var cmd = new NpgsqlCommand(sql, c);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return await cmd.ExecuteScalarAsync();
    }

    // Factor común de electricidad (kWh) para una región nueva, vigente desde el 1 de enero del año.
    private static async Task<long> FactorComunAsync(NpgsqlConnection c, string region, decimal kg,
        decimal kgCo2 = 0, decimal kgCh4 = 0, decimal kgN2o = 0) =>
        (long)(await EscalarAsync(c,
            "insert into factor_emision (fuente_id, categoria_id, descripcion, region, unidad_actividad, kg_co2e, " +
            "kg_co2, kg_ch4, kg_n2o, vigente_desde) " +
            "select (select min(id) from fuente_factor), 2, 'Red de prueba', @r, 'kwh', @k, @c, @ch4, @n2o, make_date(@a, 1, 1) " +
            "returning id",
            ("r", region), ("k", kg), ("c", kgCo2), ("ch4", kgCh4), ("n2o", kgN2o), ("a", Anio)))!;

    // Cuenta con una instalación en `region`, un registro de 1000 kWh en el mes indicado, ya calculado.
    private async Task<(HttpClient Admin, long Periodo, long Registro)> RegistroCalculadoAsync(string region, int mes)
    {
        var admin = await api.CuentaNuevaAsync();
        var periodo = (await admin.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == Anio);
        var inst = await admin.PostAsJsonAsync("/api/v1/instalaciones",
            new { nombre = "Planta " + region, pais = "CL", region });
        inst.EnsureSuccessStatusCode();
        var instalacion = (await inst.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var r = await admin.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = instalacion, periodoId = periodo.Id, categoriaId = 2,
            fechaInicio = $"{Anio}-{mes:00}-01", fechaFin = $"{Anio}-{mes:00}-28", cantidad = 1000m, unidad = "kWh",
        });
        r.EnsureSuccessStatusCode();
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await admin.PostAsync($"/api/v1/periodos/{periodo.Id}/calcular", null)).EnsureSuccessStatusCode();
        return (admin, periodo.Id, id);
    }

    private static async Task<decimal?> KgAsync(HttpClient c, long periodo, long registro) =>
        (await c.GetFromJsonAsync<List<RegistroLeido>>($"/api/v1/registros?periodo={periodo}"))!.Single(x => x.Id == registro).KgCo2e;

    private static string Region() => "T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    // --- Nueva versión ---

    [Fact]
    public async Task NuevaVersionCierraLaAnteriorYAplicaDesdeSuFecha()
    {
        await using var c = await api.ConexionAsync();
        var region = Region();
        var viejo = await FactorComunAsync(c, region, 0.5m);
        var (admin, periodo, agosto) = await RegistroCalculadoAsync(region, 8);
        Assert.Equal(500m, await KgAsync(admin, periodo, agosto));

        var nuevo = (long)(await EscalarAsync(c, "select nueva_version_factor_comun(@id, 0.4, make_date(@a, 7, 1))",
            ("id", viejo), ("a", Anio)))!;

        var hasta = (DateOnly)(await EscalarAsync(c, "select vigente_hasta from factor_emision where id = @id", ("id", viejo)))!;
        Assert.Equal(new DateOnly(Anio, 6, 30), hasta);
        Assert.NotEqual(viejo, nuevo);
        // El cálculo de agosto (que usaba la versión anterior) quedó anulado; al recalcular usa la nueva.
        Assert.Null(await KgAsync(admin, periodo, agosto));
        (await admin.PostAsync($"/api/v1/periodos/{periodo}/calcular", null)).EnsureSuccessStatusCode();
        Assert.Equal(400m, await KgAsync(admin, periodo, agosto));
    }

    [Fact]
    public async Task NuevaVersionNoTocaLosCalculosAnterioresASuFecha()
    {
        await using var c = await api.ConexionAsync();
        var region = Region();
        var viejo = await FactorComunAsync(c, region, 0.5m);
        var (admin, periodo, abril) = await RegistroCalculadoAsync(region, 4);

        await EscalarAsync(c, "select nueva_version_factor_comun(@id, 0.4, make_date(@a, 7, 1))", ("id", viejo), ("a", Anio));

        Assert.Equal(500m, await KgAsync(admin, periodo, abril));
    }

    [Fact]
    public async Task NuevaVersionNoLlevaElDesglosePorGasSalvoQueSeIndique()
    {
        await using var c = await api.ConexionAsync();
        var viejo = await FactorComunAsync(c, Region(), 0.5m, kgCo2: 0.49m, kgCh4: 0.0001m, kgN2o: 0.00001m);

        var nuevo = (long)(await EscalarAsync(c, "select nueva_version_factor_comun(@id, 0.4, make_date(@a, 7, 1))",
            ("id", viejo), ("a", Anio)))!;

        var gases = (decimal)(await EscalarAsync(c, "select kg_co2 + kg_ch4 + kg_n2o from factor_emision where id = @id", ("id", nuevo)))!;
        Assert.Equal(0m, gases);
    }

    [Fact]
    public async Task NuevaVersionRechazaFechasQueNoAvanzanOVersionRepetida()
    {
        await using var c = await api.ConexionAsync();
        var viejo = await FactorComunAsync(c, Region(), 0.5m);

        var antes = await Assert.ThrowsAsync<PostgresException>(() =>
            EscalarAsync(c, "select nueva_version_factor_comun(@id, 0.4, make_date(@a, 1, 1))", ("id", viejo), ("a", Anio)));
        Assert.Contains("debe empezar después", antes.MessageText);

        await EscalarAsync(c, "select nueva_version_factor_comun(@id, 0.4, make_date(@a, 7, 1))", ("id", viejo), ("a", Anio));
        // Ejecutar el mismo script dos veces no debe duplicar la versión.
        var repetida = await Assert.ThrowsAsync<PostgresException>(() =>
            EscalarAsync(c, "select nueva_version_factor_comun(@id, 0.4, make_date(@a, 7, 1))", ("id", viejo), ("a", Anio)));
        Assert.Contains("Ya hay una versión", repetida.MessageText);
    }

    [Fact]
    public async Task NoSeAcortaUnFactorUsadoEnUnPeriodoCerradoDespuesDeLaFecha()
    {
        await using var c = await api.ConexionAsync();
        var region = Region();
        var viejo = await FactorComunAsync(c, region, 0.5m);
        var (admin, periodo, _) = await RegistroCalculadoAsync(region, 8);
        (await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/cerrar", new { aceptarAdvertencias = true })).EnsureSuccessStatusCode();

        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            EscalarAsync(c, "select nueva_version_factor_comun(@id, 0.4, make_date(@a, 7, 1))", ("id", viejo), ("a", Anio)));
        Assert.Contains("períodos cerrados", ex.MessageText);
        Assert.Equal(DBNull.Value, await EscalarAsync(c, "select vigente_hasta from factor_emision where id = @id", ("id", viejo)));
    }

    [Fact]
    public async Task NoSeVersionaUnFactorPropio()
    {
        var admin = await api.CuentaNuevaAsync();
        var r = await admin.PostAsJsonAsync("/api/v1/factores", new
        {
            categoriaId = 2, descripcion = "Propio", unidad = "kwh", kgCo2e = 0.1m,
            vigenteDesde = $"{Anio}-01-01", fuente = "Proveedor", fuenteAnio = Anio,
        });
        var propio = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        await using var c = await api.ConexionAsync();

        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            EscalarAsync(c, "select nueva_version_factor_comun(@id, 0.4, make_date(@a, 7, 1))", ("id", propio), ("a", Anio)));
        Assert.Contains("propio de una organización", ex.MessageText);
    }

    // --- Corrección ---

    [Fact]
    public async Task CorregirCambiaElValorYAnulaLosCalculosAbiertos()
    {
        await using var c = await api.ConexionAsync();
        var region = Region();
        var id = await FactorComunAsync(c, region, 0.5m);
        var (admin, periodo, registro) = await RegistroCalculadoAsync(region, 4);

        var anulados = (int)(await EscalarAsync(c, "select corregir_factor_comun(@id, 0.45)", ("id", id)))!;

        Assert.Equal(1, anulados);
        Assert.Null(await KgAsync(admin, periodo, registro));
        (await admin.PostAsync($"/api/v1/periodos/{periodo}/calcular", null)).EnsureSuccessStatusCode();
        Assert.Equal(450m, await KgAsync(admin, periodo, registro));
    }

    [Fact]
    public async Task CorregirUnFactorConDesglosePorGasLoHaceEfectivo()
    {
        await using var c = await api.ConexionAsync();
        var region = Region();
        var id = await FactorComunAsync(c, region, 0.5m, kgCo2: 0.5m);
        var (admin, periodo, registro) = await RegistroCalculadoAsync(region, 4);

        await EscalarAsync(c, "select corregir_factor_comun(@id, 0.3)", ("id", id));
        (await admin.PostAsync($"/api/v1/periodos/{periodo}/calcular", null)).EnsureSuccessStatusCode();

        Assert.Equal(300m, await KgAsync(admin, periodo, registro));
    }

    [Fact]
    public async Task NoSeCorrigeUnFactorUsadoEnUnPeriodoCerrado()
    {
        await using var c = await api.ConexionAsync();
        var region = Region();
        var id = await FactorComunAsync(c, region, 0.5m);
        var (admin, periodo, _) = await RegistroCalculadoAsync(region, 4);
        (await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/cerrar", new { aceptarAdvertencias = true })).EnsureSuccessStatusCode();

        var ex = await Assert.ThrowsAsync<PostgresException>(() => EscalarAsync(c, "select corregir_factor_comun(@id, 0.45)", ("id", id)));
        Assert.Contains("períodos cerrados", ex.MessageText);
        Assert.Equal(0.5m, (decimal)(await EscalarAsync(c, "select kg_co2e from factor_emision where id = @id", ("id", id)))!);
    }
}
