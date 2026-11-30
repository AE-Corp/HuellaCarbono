using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

[Collection(ColeccionApi.Nombre)]
public class PeriodosTests(ApiConBaseDePrueba api)
{
    private sealed record Periodo(long Id, int Anio, bool Bloqueado);

    private static int AnioActual => DateTime.UtcNow.Year;

    private static async Task<List<Periodo>> PeriodosAsync(HttpClient c) =>
        (await c.GetFromJsonAsync<List<Periodo>>("/api/v1/periodos"))!;

    [Fact]
    public async Task CuentaNuevaTieneElPeriodoDelAnioEnCurso()
    {
        var admin = await api.CuentaNuevaAsync();

        Assert.Equal([AnioActual], (await PeriodosAsync(admin)).Select(p => p.Anio));
    }

    [Fact]
    public async Task AdminCreaElPeriodoDelAnioAnterior()
    {
        var admin = await api.CuentaNuevaAsync();

        var r = await admin.PostAsJsonAsync("/api/v1/periodos", new { anio = AnioActual - 1 });

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var creado = await r.Content.ReadFromJsonAsync<Periodo>();
        Assert.Equal(AnioActual - 1, creado!.Anio);
        Assert.False(creado.Bloqueado);
        Assert.Contains(await PeriodosAsync(admin), p => p.Id == creado.Id);
    }

    [Fact]
    public async Task AnioRepetidoDevuelve409()
    {
        var admin = await api.CuentaNuevaAsync();

        var r = await admin.PostAsJsonAsync("/api/v1/periodos", new { anio = AnioActual });

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Theory]
    [InlineData(1989)]
    [InlineData(0)]
    public async Task AnioMuyAntiguoDevuelve400(int anio)
    {
        var admin = await api.CuentaNuevaAsync();

        var r = await admin.PostAsJsonAsync("/api/v1/periodos", new { anio });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task AnioMasDeUnoEnElFuturoDevuelve400()
    {
        var admin = await api.CuentaNuevaAsync();

        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync("/api/v1/periodos", new { anio = AnioActual + 2 })).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await admin.PostAsJsonAsync("/api/v1/periodos", new { anio = AnioActual + 1 })).StatusCode);
    }

    [Theory]
    [InlineData("analista")]
    [InlineData("revisor")]
    [InlineData("auditor")]
    public async Task SoloElAdminPuedeCrearPeriodos(string rol)
    {
        var admin = await api.CuentaNuevaAsync();
        var usuario = await api.UsuarioAsync(admin, rol);

        var r = await usuario.PostAsJsonAsync("/api/v1/periodos", new { anio = AnioActual - 1 });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.DoesNotContain(await PeriodosAsync(admin), p => p.Anio == AnioActual - 1);
    }

    [Fact]
    public async Task CadaOrganizacionTieneSusPropiosPeriodos()
    {
        var a = await api.CuentaNuevaAsync();
        var b = await api.CuentaNuevaAsync();

        Assert.Equal(HttpStatusCode.Created, (await a.PostAsJsonAsync("/api/v1/periodos", new { anio = 2020 })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await b.PostAsJsonAsync("/api/v1/periodos", new { anio = 2020 })).StatusCode);
        Assert.Single(await PeriodosAsync(a), p => p.Anio == 2020);
    }

    [Fact]
    public async Task LaCreacionQuedaEnElHistorial()
    {
        var admin = await api.CuentaNuevaAsync();
        var creado = await (await admin.PostAsJsonAsync("/api/v1/periodos", new { anio = AnioActual - 1 }))
            .Content.ReadFromJsonAsync<Periodo>();

        var historial = await admin.GetFromJsonAsync<JsonElement>("/api/v1/auditoria?entidad=periodo");

        var entrada = Assert.Single(historial.GetProperty("elementos").EnumerateArray());
        Assert.Equal("crear", entrada.GetProperty("accion").GetString());
        Assert.Equal(creado!.Id, entrada.GetProperty("entidadId").GetInt64());
        Assert.Equal(AnioActual - 1, entrada.GetProperty("despues").GetProperty("anio").GetInt32());
    }
}
