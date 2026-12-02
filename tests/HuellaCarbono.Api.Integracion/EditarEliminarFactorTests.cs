using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

// Editar y eliminar factores propios. El catálogo común no se toca y un factor usado en un período cerrado
// tampoco (las cifras cerradas deben seguir apuntando al factor con que se calcularon).
[Collection(ColeccionApi.Nombre)]
public class EditarEliminarFactorTests(ApiConBaseDePrueba api)
{
    private sealed record Factor(long Id, string Descripcion, decimal KgCo2e, bool Propio);
    private sealed record Item(long Id, int Anio);
    private sealed record RegistroLeido(long Id, decimal? KgCo2e);

    private static int AnioActual => DateTime.UtcNow.Year;

    private static object DatosFactor(decimal kg = 0.1m, string descripcion = "Electricidad de mi proveedor") => new
    {
        categoriaId = 2,
        descripcion,
        region = (string?)null,
        unidad = "kwh",
        kgCo2e = kg,
        vigenteDesde = $"{AnioActual}-01-01",
        fuente = "Certificado del proveedor eléctrico",
        fuenteAnio = AnioActual,
    };

    private static async Task<long> CrearFactorAsync(HttpClient c, decimal kg = 0.1m)
    {
        var r = await c.PostAsJsonAsync("/api/v1/factores", DatosFactor(kg));
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private static async Task<List<Factor>> FactoresAsync(HttpClient c) =>
        (await c.GetFromJsonAsync<List<Factor>>("/api/v1/factores"))!;

    // Crea un registro de electricidad en el período actual y lo calcula (usa el factor propio, que tiene prioridad).
    private static async Task<(long Periodo, long Registro)> RegistroCalculadoAsync(HttpClient c)
    {
        var periodo = (await c.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual);
        var instalacion = (await c.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0];
        var r = await c.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = instalacion.Id, periodoId = periodo.Id, categoriaId = 2,
            fechaInicio = $"{AnioActual}-04-01", fechaFin = $"{AnioActual}-04-30", cantidad = 1000m, unidad = "kWh",
        });
        r.EnsureSuccessStatusCode();
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await c.PostAsync($"/api/v1/periodos/{periodo.Id}/calcular", null)).EnsureSuccessStatusCode();
        return (periodo.Id, id);
    }

    private static async Task<decimal?> KgAsync(HttpClient c, long periodo, long registro) =>
        (await c.GetFromJsonAsync<List<RegistroLeido>>($"/api/v1/registros?periodo={periodo}"))!.Single(x => x.Id == registro).KgCo2e;

    // --- Editar ---

    [Fact]
    public async Task SeEditaUnFactorPropio()
    {
        var admin = await api.CuentaNuevaAsync();
        var id = await CrearFactorAsync(admin);

        var r = await admin.PutAsJsonAsync($"/api/v1/factores/{id}", DatosFactor(0.3m, "Contrato renovado"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var f = (await FactoresAsync(admin)).Single(x => x.Id == id);
        Assert.Equal(0.3m, f.KgCo2e);
        Assert.Equal("Contrato renovado", f.Descripcion);
    }

    [Fact]
    public async Task EditarAnulaLosCalculosDePeriodosAbiertos()
    {
        var admin = await api.CuentaNuevaAsync();
        var id = await CrearFactorAsync(admin, 0.1m);
        var (periodo, registro) = await RegistroCalculadoAsync(admin);
        Assert.Equal(100m, await KgAsync(admin, periodo, registro));

        var r = await admin.PutAsJsonAsync($"/api/v1/factores/{id}", DatosFactor(0.3m));

        Assert.Equal(1, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("calculosAnulados").GetInt32());
        Assert.Null(await KgAsync(admin, periodo, registro));
        (await admin.PostAsync($"/api/v1/periodos/{periodo}/calcular", null)).EnsureSuccessStatusCode();
        Assert.Equal(300m, await KgAsync(admin, periodo, registro));
    }

    [Fact]
    public async Task NoSeEditaUnFactorDelCatalogoComun()
    {
        var admin = await api.CuentaNuevaAsync();
        var comun = (await FactoresAsync(admin)).First(f => !f.Propio);

        var r = await admin.PutAsJsonAsync($"/api/v1/factores/{comun.Id}", DatosFactor());

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task NoSeEditaUnFactorUsadoEnUnPeriodoCerrado()
    {
        var admin = await api.CuentaNuevaAsync();
        var id = await CrearFactorAsync(admin);
        var (periodo, _) = await RegistroCalculadoAsync(admin);
        (await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/cerrar", new { aceptarAdvertencias = true })).EnsureSuccessStatusCode();

        var r = await admin.PutAsJsonAsync($"/api/v1/factores/{id}", DatosFactor(0.5m));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("usado_en_periodo_cerrado", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());
        Assert.Equal(0.1m, (await FactoresAsync(admin)).Single(x => x.Id == id).KgCo2e);
    }

    [Fact]
    public async Task EditarConDatosInvalidosDevuelve400()
    {
        var admin = await api.CuentaNuevaAsync();
        var id = await CrearFactorAsync(admin);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/v1/factores/{id}", DatosFactor(-1m))).StatusCode);
    }

    [Fact]
    public async Task LaEdicionQuedaEnElHistorialConAntesYDespues()
    {
        var admin = await api.CuentaNuevaAsync();
        var id = await CrearFactorAsync(admin, 0.1m);
        (await admin.PutAsJsonAsync($"/api/v1/factores/{id}", DatosFactor(0.2m))).EnsureSuccessStatusCode();

        var entrada = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/auditoria?entidad=factor&id={id}"))
            .GetProperty("elementos")[0];

        Assert.Equal("editar", entrada.GetProperty("accion").GetString());
        Assert.Equal(0.1m, entrada.GetProperty("antes").GetProperty("kg_co2e").GetDecimal());
        Assert.Equal(0.2m, entrada.GetProperty("despues").GetProperty("kg_co2e").GetDecimal());
    }

    // --- Eliminar ---

    [Fact]
    public async Task SeEliminaUnFactorPropioSinUso()
    {
        var admin = await api.CuentaNuevaAsync();
        var id = await CrearFactorAsync(admin);

        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/v1/factores/{id}")).StatusCode);
        Assert.DoesNotContain(await FactoresAsync(admin), f => f.Id == id);
    }

    [Fact]
    public async Task EliminarUnFactorUsadoEnPeriodoAbiertoDejaElRegistroSinCalcular()
    {
        var admin = await api.CuentaNuevaAsync();
        var id = await CrearFactorAsync(admin);
        var (periodo, registro) = await RegistroCalculadoAsync(admin);

        var r = await admin.DeleteAsync($"/api/v1/factores/{id}");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(1, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("calculosAnulados").GetInt32());
        Assert.Null(await KgAsync(admin, periodo, registro));
    }

    [Fact]
    public async Task NoSeEliminaUnFactorUsadoEnUnPeriodoCerrado()
    {
        var admin = await api.CuentaNuevaAsync();
        var id = await CrearFactorAsync(admin);
        var (periodo, _) = await RegistroCalculadoAsync(admin);
        (await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/cerrar", new { aceptarAdvertencias = true })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/v1/factores/{id}")).StatusCode);
        Assert.Contains(await FactoresAsync(admin), f => f.Id == id);
    }

    [Fact]
    public async Task NoSeEliminaUnFactorDelCatalogoComun()
    {
        var admin = await api.CuentaNuevaAsync();
        var comun = (await FactoresAsync(admin)).First(f => !f.Propio);

        Assert.Equal(HttpStatusCode.Forbidden, (await admin.DeleteAsync($"/api/v1/factores/{comun.Id}")).StatusCode);
    }

    [Fact]
    public async Task OtraOrganizacionNoPuedeEditarNiEliminarlo()
    {
        var duena = await api.CuentaNuevaAsync();
        var otra = await api.CuentaNuevaAsync();
        var id = await CrearFactorAsync(duena);

        Assert.Equal(HttpStatusCode.NotFound, (await otra.PutAsJsonAsync($"/api/v1/factores/{id}", DatosFactor(9m))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otra.DeleteAsync($"/api/v1/factores/{id}")).StatusCode);
        Assert.Equal(0.1m, (await FactoresAsync(duena)).Single(x => x.Id == id).KgCo2e);
    }

    [Theory]
    [InlineData("analista")]
    [InlineData("auditor")]
    public async Task SoloElAdminEditaYElimina(string rol)
    {
        var admin = await api.CuentaNuevaAsync();
        var usuario = await api.UsuarioAsync(admin, rol);
        var id = await CrearFactorAsync(admin);

        Assert.Equal(HttpStatusCode.Forbidden, (await usuario.PutAsJsonAsync($"/api/v1/factores/{id}", DatosFactor(9m))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await usuario.DeleteAsync($"/api/v1/factores/{id}")).StatusCode);
    }

    [Fact]
    public async Task LaEliminacionQuedaEnElHistorial()
    {
        var admin = await api.CuentaNuevaAsync();
        var id = await CrearFactorAsync(admin, 0.15m);
        (await admin.DeleteAsync($"/api/v1/factores/{id}")).EnsureSuccessStatusCode();

        var entrada = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/auditoria?entidad=factor&id={id}"))
            .GetProperty("elementos")[0];

        Assert.Equal("eliminar", entrada.GetProperty("accion").GetString());
        Assert.Equal(0.15m, entrada.GetProperty("antes").GetProperty("kg_co2e").GetDecimal());
    }
}
