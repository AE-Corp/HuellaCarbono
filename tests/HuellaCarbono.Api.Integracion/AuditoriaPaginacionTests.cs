using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

// El historial se pagina en la API: cada página trae el total de entradas que cumplen el filtro.
[Collection(ColeccionApi.Nombre)]
public class AuditoriaPaginacionTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio);

    private static async Task<HttpClient> CuentaConRegistrosAsync(ApiConBaseDePrueba api, int cantidad)
    {
        var admin = await api.CuentaNuevaAsync();
        var anio = DateTime.UtcNow.Year;
        var periodo = (await admin.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == anio);
        var instalacion = (await admin.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0];
        for (var i = 1; i <= cantidad; i++)
        {
            (await admin.PostAsJsonAsync("/api/v1/registros", new
            {
                instalacionId = instalacion.Id, periodoId = periodo.Id, categoriaId = 2,
                fechaInicio = $"{anio}-04-01", fechaFin = $"{anio}-04-30",
                cantidad = 100m * i, unidad = "kWh",
            })).EnsureSuccessStatusCode();
        }
        return admin;
    }

    private static Task<JsonElement> PaginaAsync(HttpClient c, int pagina, int tamano) =>
        c.GetFromJsonAsync<JsonElement>($"/api/v1/auditoria?entidad=registro_actividad&pagina={pagina}&tamano={tamano}");

    [Fact]
    public async Task CadaPaginaTraeElTotalYSuTamano()
    {
        var admin = await CuentaConRegistrosAsync(api, 5);

        var primera = await PaginaAsync(admin, 1, 2);
        var ultima = await PaginaAsync(admin, 3, 2);

        Assert.Equal(5, primera.GetProperty("total").GetInt32());
        Assert.Equal(2, primera.GetProperty("tamano").GetInt32());
        Assert.Equal(2, primera.GetProperty("elementos").GetArrayLength());
        Assert.True(primera.GetProperty("hayMas").GetBoolean());

        Assert.Equal(5, ultima.GetProperty("total").GetInt32());
        Assert.Equal(1, ultima.GetProperty("elementos").GetArrayLength());
        Assert.False(ultima.GetProperty("hayMas").GetBoolean());
    }

    [Fact]
    public async Task LasPaginasNoRepitenNiPierdenEntradas()
    {
        var admin = await CuentaConRegistrosAsync(api, 5);

        var ids = new List<long>();
        for (var p = 1; p <= 3; p++)
            ids.AddRange((await PaginaAsync(admin, p, 2)).GetProperty("elementos").EnumerateArray()
                .Select(e => e.GetProperty("id").GetInt64()));

        Assert.Equal(5, ids.Distinct().Count());
        Assert.Equal(ids.OrderDescending(), ids);
    }

    [Fact]
    public async Task UnaPaginaMasAllaDelFinalVieneVaciaPeroConElTotal()
    {
        var admin = await CuentaConRegistrosAsync(api, 3);

        var pagina = await PaginaAsync(admin, 9, 2);

        Assert.Equal(0, pagina.GetProperty("elementos").GetArrayLength());
        Assert.Equal(3, pagina.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task SinResultadosElTotalEsCero()
    {
        var admin = await api.CuentaNuevaAsync();

        var pagina = await PaginaAsync(admin, 1, 10);

        Assert.Equal(0, pagina.GetProperty("total").GetInt32());
        Assert.False(pagina.GetProperty("hayMas").GetBoolean());
    }
}
