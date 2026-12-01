using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

[Collection(ColeccionApi.Nombre)]
public class FactoresTests(ApiConBaseDePrueba api)
{
    private sealed record Factor(long Id, int CategoriaId, string Descripcion, string? Region, string Unidad,
        decimal KgCo2e, bool Propio);

    private sealed record Item(long Id, int Anio);

    private sealed record RegistroLeido(long Id, decimal? KgCo2e);

    // Categoría 2 = Electricidad adquirida (db/02_seed.sql), con factor común regional para Chile.
    private const int Electricidad = 2;

    private static int AnioActual => DateTime.UtcNow.Year;

    private static object NuevoFactor(decimal kg = 0.1m, string? region = null, string unidad = "kwh") => new
    {
        categoriaId = Electricidad,
        descripcion = "Electricidad de mi proveedor",
        region,
        unidad,
        kgCo2e = kg,
        vigenteDesde = $"{AnioActual}-01-01",
        fuente = "Certificado del proveedor eléctrico",
        fuenteAnio = AnioActual,
    };

    private static async Task<List<Factor>> FactoresAsync(HttpClient c) =>
        (await c.GetFromJsonAsync<List<Factor>>("/api/v1/factores"))!;

    [Fact]
    public async Task AdminAgregaUnFactorPropio()
    {
        var admin = await api.CuentaNuevaAsync();

        var r = await admin.PostAsJsonAsync("/api/v1/factores", NuevoFactor());

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var factores = await FactoresAsync(admin);
        var propio = Assert.Single(factores, f => f.Propio);
        Assert.Equal(id, propio.Id);
        Assert.Equal(0.1m, propio.KgCo2e);
        Assert.Contains(factores, f => !f.Propio); // también ve el catálogo común
    }

    [Fact]
    public async Task OtraOrganizacionNoVeElFactorPropio()
    {
        var a = await api.CuentaNuevaAsync();
        var b = await api.CuentaNuevaAsync();

        (await a.PostAsJsonAsync("/api/v1/factores", NuevoFactor())).EnsureSuccessStatusCode();

        Assert.DoesNotContain(await FactoresAsync(b), f => f.Propio);
    }

    [Theory]
    [InlineData("analista")]
    [InlineData("revisor")]
    [InlineData("auditor")]
    public async Task SoloElAdminGestionaFactores(string rol)
    {
        var admin = await api.CuentaNuevaAsync();
        var usuario = await api.UsuarioAsync(admin, rol);

        Assert.Equal(HttpStatusCode.Forbidden, (await usuario.PostAsJsonAsync("/api/v1/factores", NuevoFactor())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await usuario.GetAsync("/api/v1/factores")).StatusCode);
        Assert.DoesNotContain(await FactoresAsync(admin), f => f.Propio);
    }

    [Fact]
    public async Task DatosInvalidosDevuelven400()
    {
        var admin = await api.CuentaNuevaAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/factores", NuevoFactor(kg: 0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/factores", NuevoFactor(unidad: "barriles"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/factores", NuevoFactor(region: "C L!"))).StatusCode);
    }

    [Fact]
    public async Task FactorRepetidoDevuelve409()
    {
        var admin = await api.CuentaNuevaAsync();

        (await admin.PostAsJsonAsync("/api/v1/factores", NuevoFactor())).EnsureSuccessStatusCode();
        var r = await admin.PostAsJsonAsync("/api/v1/factores", NuevoFactor(kg: 0.2m));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    // El cálculo usa el factor propio aunque el catálogo común tenga uno regional para Chile;
    // la otra organización sigue calculando con el catálogo común.
    [Fact]
    public async Task ElCalculoUsaElFactorPropioSoloEnSuOrganizacion()
    {
        var conPropio = await api.CuentaNuevaAsync();
        var sinPropio = await api.CuentaNuevaAsync();
        (await conPropio.PostAsJsonAsync("/api/v1/factores", NuevoFactor(kg: 0.1m))).EnsureSuccessStatusCode();

        Assert.Equal(100m, await CalcularMilKwhAsync(conPropio));
        Assert.NotEqual(100m, await CalcularMilKwhAsync(sinPropio));
    }

    [Fact]
    public async Task LaCreacionQuedaEnElHistorial()
    {
        var admin = await api.CuentaNuevaAsync();
        (await admin.PostAsJsonAsync("/api/v1/factores", NuevoFactor())).EnsureSuccessStatusCode();

        var historial = await admin.GetFromJsonAsync<JsonElement>("/api/v1/auditoria?entidad=factor");

        var entrada = Assert.Single(historial.GetProperty("elementos").EnumerateArray());
        Assert.Equal("crear", entrada.GetProperty("accion").GetString());
        Assert.Equal(0.1m, entrada.GetProperty("despues").GetProperty("kg_co2e").GetDecimal());
    }

    private static async Task<decimal?> CalcularMilKwhAsync(HttpClient admin)
    {
        var instalacion = (await admin.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0];
        var periodo = (await admin.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual);

        (await admin.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = instalacion.Id,
            periodoId = periodo.Id,
            categoriaId = Electricidad,
            fechaInicio = $"{AnioActual}-02-01",
            fechaFin = $"{AnioActual}-02-28",
            cantidad = 1000m,
            unidad = "kWh",
        })).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/v1/periodos/{periodo.Id}/calcular", null)).EnsureSuccessStatusCode();

        var registros = await admin.GetFromJsonAsync<List<RegistroLeido>>($"/api/v1/registros?periodo={periodo.Id}");
        return Assert.Single(registros!).KgCo2e;
    }
}
