using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

// T9: año base, metas de reducción y /dashboard/vs-anio-base.
[Collection(ColeccionApi.Nombre)]
public class MetasTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio);

    private static int AnioActual => DateTime.UtcNow.Year;
    private static int AnioAnterior => AnioActual - 1;

    private static Task<HttpResponseMessage> AnioBaseAsync(HttpClient c, int? anioBase) =>
        c.PutAsJsonAsync("/api/v1/organizacion/anio-base", new { anioBase });

    private static Task<HttpResponseMessage> MetaAsync(HttpClient c, string? alcance, int anioObjetivo, decimal porcentaje) =>
        c.PostAsJsonAsync("/api/v1/organizacion/metas", new { alcance, anioObjetivo, porcentaje });

    private static async Task<long> PeriodoAsync(HttpClient admin, int anio)
    {
        var existente = (await admin.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.SingleOrDefault(p => p.Anio == anio);
        if (existente is not null) return existente.Id;
        var r = await admin.PostAsJsonAsync("/api/v1/periodos", new { anio });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private static async Task<string> CodigoAsync(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString()!;

    // Organización con año base el año anterior (1 t de electricidad) y el año actual con 0,9 t.
    private async Task<(HttpClient Admin, long Base, long Actual)> ConEmisionesAsync()
    {
        var admin = await api.CuentaNuevaAsync();
        (await admin.PostAsJsonAsync("/api/v1/factores", new
        {
            categoriaId = 2, descripcion = "Electricidad de prueba", unidad = "kwh", kgCo2e = 1m,
            vigenteDesde = $"{AnioAnterior}-01-01", fuente = "Fuente de prueba", fuenteAnio = AnioAnterior,
        })).EnsureSuccessStatusCode();
        var instalacion = (await admin.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0].Id;
        var periodoBase = await PeriodoAsync(admin, AnioAnterior);
        var periodoActual = await PeriodoAsync(admin, AnioActual);
        foreach (var (periodo, anio, kwh) in new[] { (periodoBase, AnioAnterior, 1000m), (periodoActual, AnioActual, 900m) })
        {
            (await admin.PostAsJsonAsync("/api/v1/registros", new
            {
                instalacionId = instalacion, periodoId = periodo, categoriaId = 2,
                fechaInicio = $"{anio}-03-01", fechaFin = $"{anio}-03-31", cantidad = kwh, unidad = "kWh",
            })).EnsureSuccessStatusCode();
            (await admin.PostAsync($"/api/v1/periodos/{periodo}/calcular", null)).EnsureSuccessStatusCode();
        }
        (await AnioBaseAsync(admin, AnioAnterior)).EnsureSuccessStatusCode();
        return (admin, periodoBase, periodoActual);
    }

    [Fact]
    public async Task UnaCuentaNuevaTieneComoAnioBaseElAnioEnCursoYNingunaMeta()
    {
        var admin = await api.CuentaNuevaAsync();

        var metas = await admin.GetFromJsonAsync<JsonElement>("/api/v1/organizacion/metas");

        Assert.Equal(AnioActual, metas.GetProperty("anioBase").GetInt32());
        Assert.Empty(metas.GetProperty("metas").EnumerateArray());
    }

    [Fact]
    public async Task ElAnioBaseDebeTenerPeriodoYQuedaEnElHistorial()
    {
        var admin = await api.CuentaNuevaAsync();

        var sinPeriodo = await AnioBaseAsync(admin, AnioAnterior);
        Assert.Equal(HttpStatusCode.BadRequest, sinPeriodo.StatusCode);
        Assert.Equal("periodo_inexistente", await CodigoAsync(sinPeriodo));

        await PeriodoAsync(admin, AnioAnterior);
        (await AnioBaseAsync(admin, AnioAnterior)).EnsureSuccessStatusCode();

        Assert.Equal(AnioAnterior, (await admin.GetFromJsonAsync<JsonElement>("/api/v1/organizacion/metas"))
            .GetProperty("anioBase").GetInt32());
        var historial = await admin.GetFromJsonAsync<JsonElement>("/api/v1/auditoria?entidad=organizacion");
        var cambio = historial.GetProperty("elementos").EnumerateArray().First();
        Assert.Equal(AnioActual, cambio.GetProperty("antes").GetProperty("anio_base").GetInt32());
        Assert.Equal(AnioAnterior, cambio.GetProperty("despues").GetProperty("anio_base").GetInt32());
    }

    [Fact]
    public async Task ElAdministradorCreaYEliminaMetasConSuHistorial()
    {
        var admin = await api.CuentaNuevaAsync();

        var creada = await MetaAsync(admin, null, AnioActual + 5, 42.5m);
        Assert.Equal(HttpStatusCode.Created, creada.StatusCode);
        var id = (await creada.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await MetaAsync(admin, "1", AnioActual + 5, 30m)).EnsureSuccessStatusCode();

        var metas = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/organizacion/metas")).GetProperty("metas")
            .EnumerateArray().ToList();
        Assert.Equal(2, metas.Count);
        Assert.Equal(JsonValueKind.Null, metas[0].GetProperty("alcance").ValueKind);   // el total primero
        Assert.Equal(42.5m, metas[0].GetProperty("porcentaje").GetDecimal());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/organizacion/metas/{id}")).StatusCode);
        var acciones = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/auditoria?entidad=meta_reduccion"))
            .GetProperty("elementos").EnumerateArray().Select(e => e.GetProperty("accion").GetString()).ToList();
        Assert.Equal(["eliminar", "crear", "crear"], acciones);
    }

    [Fact]
    public async Task UnaMetaRepetidaOInvalidaSeRechaza()
    {
        var admin = await api.CuentaNuevaAsync();
        (await MetaAsync(admin, "2", AnioActual + 4, 50m)).EnsureSuccessStatusCode();

        var repetida = await MetaAsync(admin, "2", AnioActual + 4, 60m);
        Assert.Equal(HttpStatusCode.Conflict, repetida.StatusCode);
        Assert.Equal("meta_duplicada", await CodigoAsync(repetida));
        // Mismo año, otro alcance: es otra meta.
        (await MetaAsync(admin, null, AnioActual + 4, 50m)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.BadRequest, (await MetaAsync(admin, null, AnioActual, 50m)).StatusCode);     // = año base
        Assert.Equal(HttpStatusCode.BadRequest, (await MetaAsync(admin, null, AnioActual + 4, 0m)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await MetaAsync(admin, null, AnioActual + 4, 120m)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await MetaAsync(admin, "4", AnioActual + 4, 10m)).StatusCode);
    }

    [Fact]
    public async Task ElAnioBaseNoSeQuitaNiSeMueveMasAllaDeUnaMeta()
    {
        var admin = await api.CuentaNuevaAsync();
        await PeriodoAsync(admin, AnioActual + 1);
        (await MetaAsync(admin, null, AnioActual + 1, 10m)).EnsureSuccessStatusCode();

        var quitar = await AnioBaseAsync(admin, null);
        Assert.Equal(HttpStatusCode.Conflict, quitar.StatusCode);
        Assert.Equal("metas_incompatibles", await CodigoAsync(quitar));
        Assert.Equal(HttpStatusCode.Conflict, (await AnioBaseAsync(admin, AnioActual + 1)).StatusCode);
    }

    [Fact]
    public async Task SinAnioBaseNoSeCreanMetas()
    {
        var admin = await api.CuentaNuevaAsync();
        (await AnioBaseAsync(admin, null)).EnsureSuccessStatusCode();

        var r = await MetaAsync(admin, null, AnioActual + 5, 50m);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("sin_anio_base", await CodigoAsync(r));
    }

    [Theory]
    [InlineData("analista")]
    [InlineData("revisor")]
    [InlineData("auditor")]
    public async Task SoloElAdministradorCambiaMetasPeroTodosLasVen(string rol)
    {
        var admin = await api.CuentaNuevaAsync();
        var usuario = await api.UsuarioAsync(admin, rol);

        Assert.Equal(HttpStatusCode.Forbidden, (await MetaAsync(usuario, null, AnioActual + 5, 50m)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AnioBaseAsync(usuario, null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await usuario.GetAsync("/api/v1/organizacion/metas")).StatusCode);
    }

    [Fact]
    public async Task NoSeEliminaLaMetaDeOtraOrganizacion()
    {
        var admin = await api.CuentaNuevaAsync();
        var creada = await MetaAsync(admin, null, AnioActual + 5, 50m);
        var id = (await creada.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var otra = await api.CuentaNuevaAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await otra.DeleteAsync($"/api/v1/organizacion/metas/{id}")).StatusCode);
    }

    [Fact]
    public async Task ElPanelComparaConElAnioBaseYEvaluaLaTrayectoria()
    {
        var (admin, _, actual) = await ConEmisionesAsync();
        // −50 % en 5 años desde el año base: el primer año se esperan 0,9 t (−10 %), y hay 0,9 t → en camino.
        (await MetaAsync(admin, null, AnioAnterior + 5, 50m)).EnsureSuccessStatusCode();
        // −50 % en 2 años: el primer año se esperan 0,75 t → no va en camino.
        (await MetaAsync(admin, "2", AnioAnterior + 2, 50m)).EnsureSuccessStatusCode();
        // Alcance 1 sin emisiones en el año base: no se puede evaluar.
        (await MetaAsync(admin, "1", AnioAnterior + 5, 30m)).EnsureSuccessStatusCode();

        var panel = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/dashboard/vs-anio-base?periodo={actual}");

        Assert.Equal(AnioAnterior, panel.GetProperty("anioBase").GetInt32());
        Assert.Equal(1.000m, panel.GetProperty("base").GetProperty("totalTCo2e").GetDecimal());
        Assert.Equal(0.900m, panel.GetProperty("actual").GetProperty("totalTCo2e").GetDecimal());
        Assert.Equal(-0.1m, panel.GetProperty("variacion").GetProperty("total").GetDecimal());

        var metas = panel.GetProperty("metas").EnumerateArray().ToList();
        var total = metas.Single(m => m.GetProperty("alcance").ValueKind == JsonValueKind.Null);
        Assert.Equal(0.500m, total.GetProperty("objetivoTCo2e").GetDecimal());
        Assert.Equal(0.900m, total.GetProperty("esperadoTCo2e").GetDecimal());
        Assert.Equal(0.1m, total.GetProperty("reduccion").GetDecimal());
        Assert.True(total.GetProperty("enCamino").GetBoolean());

        var alcance2 = metas.Single(m => m.GetProperty("alcance").GetString() == "2");
        Assert.Equal(0.750m, alcance2.GetProperty("esperadoTCo2e").GetDecimal());
        Assert.False(alcance2.GetProperty("enCamino").GetBoolean());

        var alcance1 = metas.Single(m => m.GetProperty("alcance").GetString() == "1");
        Assert.Equal(JsonValueKind.Null, alcance1.GetProperty("enCamino").ValueKind);
        Assert.Equal(JsonValueKind.Null, alcance1.GetProperty("reduccion").ValueKind);
    }

    [Fact]
    public async Task ElPanelDelPropioAnioBaseNoTieneVariacion()
    {
        var (admin, periodoBase, _) = await ConEmisionesAsync();

        var panel = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/dashboard/vs-anio-base?periodo={periodoBase}");

        Assert.Equal(0m, panel.GetProperty("variacion").GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task SinAnioBaseElPanelSoloTraeElPeriodo()
    {
        var admin = await api.CuentaNuevaAsync();
        (await AnioBaseAsync(admin, null)).EnsureSuccessStatusCode();
        var periodo = await PeriodoAsync(admin, AnioActual);

        var panel = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/dashboard/vs-anio-base?periodo={periodo}");

        Assert.Equal(JsonValueKind.Null, panel.GetProperty("anioBase").ValueKind);
        Assert.Equal(JsonValueKind.Null, panel.GetProperty("base").ValueKind);
        Assert.Empty(panel.GetProperty("metas").EnumerateArray());
    }

    [Fact]
    public async Task ElPanelDeOtraOrganizacionNoExiste()
    {
        var (_, _, actual) = await ConEmisionesAsync();
        var otra = await api.CuentaNuevaAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await otra.GetAsync($"/api/v1/dashboard/vs-anio-base?periodo={actual}")).StatusCode);
    }
}
