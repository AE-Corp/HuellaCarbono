using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

// /dashboard/*: total por alcance, por instalación, por categoría y serie mensual (T8).
// Se usan factores propios con valores elegidos para que las cuentas sean exactas.
[Collection(ColeccionApi.Nombre)]
public class DashboardTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio, string Nombre);

    private const int Diesel = 1;        // Alcance 1
    private const int Electricidad = 2;  // Alcance 2
    private static int AnioActual => DateTime.UtcNow.Year;

    private static async Task FactorPropioAsync(HttpClient admin, int categoria, string unidad, decimal kg) =>
        (await admin.PostAsJsonAsync("/api/v1/factores", new
        {
            categoriaId = categoria,
            descripcion = $"Factor de prueba {categoria}",
            unidad,
            kgCo2e = kg,
            vigenteDesde = $"{AnioActual}-01-01",
            fuente = "Fuente de prueba",
            fuenteAnio = AnioActual,
        })).EnsureSuccessStatusCode();

    private static async Task<long> PeriodoAsync(HttpClient c) =>
        (await c.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual).Id;

    private static async Task<long> PrimeraInstalacionAsync(HttpClient c) =>
        (await c.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0].Id;

    private static async Task<long> InstalacionAsync(HttpClient admin, string nombre)
    {
        var r = await admin.PostAsJsonAsync("/api/v1/instalaciones", new { nombre, pais = "CL" });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private static async Task RegistroAsync(HttpClient c, long periodo, long instalacion, int categoria,
        string desde, string hasta, decimal cantidad, string unidad) =>
        (await c.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = instalacion,
            periodoId = periodo,
            categoriaId = categoria,
            fechaInicio = $"{AnioActual}-{desde}",
            fechaFin = $"{AnioActual}-{hasta}",
            cantidad,
            unidad,
        })).EnsureSuccessStatusCode();

    private static async Task CalcularAsync(HttpClient c, long periodo) =>
        (await c.PostAsync($"/api/v1/periodos/{periodo}/calcular", null)).EnsureSuccessStatusCode();

    private static async Task<JsonElement> PanelAsync(HttpClient c, string panel, long periodo) =>
        await c.GetFromJsonAsync<JsonElement>($"/api/v1/dashboard/{panel}?periodo={periodo}");

    private static decimal Alcance(JsonElement porAlcance, string alcance) =>
        porAlcance.EnumerateArray().Single(a => a.GetProperty("alcance").GetString() == alcance)
            .GetProperty("tCo2e").GetDecimal();

    // Alcance 1 y 2 con 1.000,4 kg cada uno: 1,000 t + 1,000 t por alcance, pero el total es 2,001 t (2.000,8 kg).
    private async Task<(HttpClient Admin, long Periodo)> DosAlcancesConRedondeoAsync()
    {
        var admin = await api.CuentaNuevaAsync();
        await FactorPropioAsync(admin, Diesel, "l", 1.0004m);
        await FactorPropioAsync(admin, Electricidad, "kwh", 1.0004m);
        var periodo = await PeriodoAsync(admin);
        var instalacion = await PrimeraInstalacionAsync(admin);
        await RegistroAsync(admin, periodo, instalacion, Diesel, "03-01", "03-31", 1000m, "l");
        await RegistroAsync(admin, periodo, instalacion, Electricidad, "03-01", "03-31", 1000m, "kWh");
        await CalcularAsync(admin, periodo);
        return (admin, periodo);
    }

    [Fact]
    public async Task ElResumenRedondeaElTotalUnaSolaVezComoLasExportaciones()
    {
        var (admin, periodo) = await DosAlcancesConRedondeoAsync();

        var resumen = await PanelAsync(admin, "resumen", periodo);

        Assert.Equal(1.000m, Alcance(resumen.GetProperty("porAlcance"), "1"));
        Assert.Equal(1.000m, Alcance(resumen.GetProperty("porAlcance"), "2"));
        Assert.Equal(2.001m, resumen.GetProperty("totalTCo2e").GetDecimal());

        // Mismo total que el Historial guarda al calcular.
        var calculo = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/auditoria?entidad=periodo"))
            .GetProperty("elementos").EnumerateArray().First(e => e.GetProperty("accion").GetString() == "calcular");
        Assert.Equal(2.001m, calculo.GetProperty("despues").GetProperty("total_tco2e").GetDecimal());
    }

    [Fact]
    public async Task PorInstalacionOrdenaDeMayorAMenorConSuDesglosePorAlcance()
    {
        var admin = await api.CuentaNuevaAsync();
        await FactorPropioAsync(admin, Diesel, "l", 2m);
        await FactorPropioAsync(admin, Electricidad, "kwh", 1m);
        var periodo = await PeriodoAsync(admin);
        var oficina = await PrimeraInstalacionAsync(admin);
        var planta = await InstalacionAsync(admin, "Planta norte");
        var sinDatos = await InstalacionAsync(admin, "Bodega vacía");
        await RegistroAsync(admin, periodo, oficina, Electricidad, "01-01", "01-31", 500m, "kWh");
        await RegistroAsync(admin, periodo, planta, Electricidad, "01-01", "01-31", 1000m, "kWh");
        await RegistroAsync(admin, periodo, planta, Diesel, "02-01", "02-28", 1500m, "l");
        await CalcularAsync(admin, periodo);

        var panel = await PanelAsync(admin, "por-instalacion", periodo);

        var filas = panel.GetProperty("instalaciones").EnumerateArray().ToList();
        Assert.Equal([planta, oficina], filas.Select(f => f.GetProperty("instalacionId").GetInt64()));
        Assert.DoesNotContain(filas, f => f.GetProperty("instalacionId").GetInt64() == sinDatos);
        Assert.Equal("Planta norte", filas[0].GetProperty("nombre").GetString());
        Assert.Equal(2, filas[0].GetProperty("registros").GetInt32());
        Assert.Equal(4.000m, filas[0].GetProperty("tCo2e").GetDecimal());
        Assert.Equal(3.000m, Alcance(filas[0].GetProperty("porAlcance"), "1"));
        Assert.Equal(1.000m, Alcance(filas[0].GetProperty("porAlcance"), "2"));
        Assert.Equal(0m, Alcance(filas[0].GetProperty("porAlcance"), "3"));
        Assert.Equal(0.500m, filas[1].GetProperty("tCo2e").GetDecimal());
        Assert.Equal(4.500m, panel.GetProperty("totalTCo2e").GetDecimal());
    }

    [Fact]
    public async Task PorCategoriaIndicaAlcanceYCantidadDeRegistros()
    {
        var admin = await api.CuentaNuevaAsync();
        await FactorPropioAsync(admin, Diesel, "l", 2m);
        await FactorPropioAsync(admin, Electricidad, "kwh", 1m);
        var periodo = await PeriodoAsync(admin);
        var instalacion = await PrimeraInstalacionAsync(admin);
        await RegistroAsync(admin, periodo, instalacion, Electricidad, "01-01", "01-31", 300m, "kWh");
        await RegistroAsync(admin, periodo, instalacion, Electricidad, "02-01", "02-28", 300m, "kWh");
        await RegistroAsync(admin, periodo, instalacion, Diesel, "02-01", "02-28", 1000m, "l");
        // Sin calcular: no cuenta.
        await CalcularAsync(admin, periodo);
        await RegistroAsync(admin, periodo, instalacion, Electricidad, "03-01", "03-31", 9999m, "kWh");

        var panel = await PanelAsync(admin, "por-categoria", periodo);

        var filas = panel.GetProperty("categorias").EnumerateArray().ToList();
        Assert.Equal(2, filas.Count);
        Assert.Equal(Diesel, filas[0].GetProperty("categoriaId").GetInt32());
        Assert.Equal("1", filas[0].GetProperty("alcance").GetString());
        Assert.Equal(2.000m, filas[0].GetProperty("tCo2e").GetDecimal());
        Assert.Equal(Electricidad, filas[1].GetProperty("categoriaId").GetInt32());
        Assert.Equal("S2_ELEC", filas[1].GetProperty("codigo").GetString());
        Assert.Equal(2, filas[1].GetProperty("registros").GetInt32());
        Assert.Equal(0.600m, filas[1].GetProperty("tCo2e").GetDecimal());
        Assert.Equal(2.600m, panel.GetProperty("totalTCo2e").GetDecimal());
    }

    [Fact]
    public async Task LaSerieMensualRepartePorDiasYTraeLosDoceMeses()
    {
        var admin = await api.CuentaNuevaAsync();
        await FactorPropioAsync(admin, Electricidad, "kwh", 1m);
        await FactorPropioAsync(admin, Diesel, "l", 1m);
        var periodo = await PeriodoAsync(admin);
        var instalacion = await PrimeraInstalacionAsync(admin);
        // 31 días: 17 en enero y 14 en febrero → 1,7 t y 1,4 t.
        await RegistroAsync(admin, periodo, instalacion, Electricidad, "01-15", "02-14", 3100m, "kWh");
        await RegistroAsync(admin, periodo, instalacion, Diesel, "02-01", "02-28", 500m, "l");
        await CalcularAsync(admin, periodo);

        var serie = await PanelAsync(admin, "serie-mensual", periodo);

        Assert.Equal(AnioActual, serie.GetProperty("anio").GetInt32());
        var meses = serie.GetProperty("meses").EnumerateArray().ToList();
        Assert.Equal(Enumerable.Range(1, 12).Select(m => $"{AnioActual}-{m:D2}"),
            meses.Select(m => m.GetProperty("mes").GetString()));
        Assert.Equal(1.700m, meses[0].GetProperty("tCo2e").GetDecimal());
        Assert.Equal(1.700m, Alcance(meses[0].GetProperty("porAlcance"), "2"));
        Assert.Equal(1.900m, meses[1].GetProperty("tCo2e").GetDecimal());
        Assert.Equal(1.400m, Alcance(meses[1].GetProperty("porAlcance"), "2"));
        Assert.Equal(0.500m, Alcance(meses[1].GetProperty("porAlcance"), "1"));
        Assert.All(meses.Skip(2), m => Assert.Equal(0m, m.GetProperty("tCo2e").GetDecimal()));
        Assert.Equal(3.600m, serie.GetProperty("totalTCo2e").GetDecimal());
    }

    [Fact]
    public async Task UnPeriodoSinCalculosDevuelvePanelesVacios()
    {
        var admin = await api.CuentaNuevaAsync();
        var periodo = await PeriodoAsync(admin);

        Assert.Empty((await PanelAsync(admin, "por-instalacion", periodo)).GetProperty("instalaciones").EnumerateArray());
        Assert.Empty((await PanelAsync(admin, "por-categoria", periodo)).GetProperty("categorias").EnumerateArray());
        var serie = await PanelAsync(admin, "serie-mensual", periodo);
        Assert.Equal(12, serie.GetProperty("meses").GetArrayLength());
        Assert.Equal(0m, serie.GetProperty("totalTCo2e").GetDecimal());
    }

    [Theory]
    [InlineData("por-instalacion")]
    [InlineData("por-categoria")]
    [InlineData("serie-mensual")]
    public async Task ElPeriodoDeOtraOrganizacionNoExiste(string panel)
    {
        var (_, periodoAjeno) = await DosAlcancesConRedondeoAsync();
        var otra = await api.CuentaNuevaAsync();

        var r = await otra.GetAsync($"/api/v1/dashboard/{panel}?periodo={periodoAjeno}");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task ElResumenDeOtraOrganizacionVieneVacio()
    {
        var (_, periodoAjeno) = await DosAlcancesConRedondeoAsync();
        var otra = await api.CuentaNuevaAsync();

        var resumen = await PanelAsync(otra, "resumen", periodoAjeno);

        Assert.Equal(0m, resumen.GetProperty("totalTCo2e").GetDecimal());
        Assert.Empty(resumen.GetProperty("porAlcance").EnumerateArray());
    }

    [Theory]
    [InlineData("auditor")]
    [InlineData("revisor")]
    [InlineData("analista")]
    public async Task TodosLosRolesVenLosPaneles(string rol)
    {
        var (admin, periodo) = await DosAlcancesConRedondeoAsync();
        var usuario = await api.UsuarioAsync(admin, rol);

        var serie = await PanelAsync(usuario, "serie-mensual", periodo);

        Assert.Equal(2.001m, serie.GetProperty("totalTCo2e").GetDecimal());
    }

    [Fact]
    public async Task SinSesionNoSeVen()
    {
        var anonimo = api.Cliente();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/api/v1/dashboard/por-categoria?periodo=1")).StatusCode);
    }
}
