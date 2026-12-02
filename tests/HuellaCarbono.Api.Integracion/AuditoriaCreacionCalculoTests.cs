using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

// Crear un registro y calcular un período quedan en el historial, igual que editar y eliminar.
[Collection(ColeccionApi.Nombre)]
public class AuditoriaCreacionCalculoTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio);

    private static int AnioActual => DateTime.UtcNow.Year;

    private static async Task<(long Periodo, long Instalacion)> DatosAsync(HttpClient c)
    {
        var periodo = (await c.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual);
        var instalacion = (await c.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0];
        return (periodo.Id, instalacion.Id);
    }

    private static async Task<long> CrearAsync(HttpClient c, long periodo, long instalacion, int categoria,
        decimal cantidad, string unidad, string? documento = null)
    {
        var r = await c.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = instalacion,
            periodoId = periodo,
            categoriaId = categoria,
            fechaInicio = $"{AnioActual}-04-01",
            fechaFin = $"{AnioActual}-04-30",
            cantidad,
            unidad,
            referenciaDoc = documento,
        });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private static async Task<JsonElement> HistorialAsync(HttpClient c, string entidad, long id) =>
        (await c.GetFromJsonAsync<JsonElement>($"/api/v1/auditoria?entidad={entidad}&id={id}")).GetProperty("elementos");

    [Fact]
    public async Task CrearRegistroQuedaEnElHistorialConSusValoresIniciales()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);

        var id = await CrearAsync(admin, periodo, instalacion, 2, 480m, "kWh", "FAC-700");

        var historial = await HistorialAsync(admin, "registro_actividad", id);
        var entrada = Assert.Single(historial.EnumerateArray());
        Assert.Equal("crear", entrada.GetProperty("accion").GetString());
        Assert.Equal(JsonValueKind.Null, entrada.GetProperty("antes").ValueKind);
        var despues = entrada.GetProperty("despues");
        Assert.Equal(480m, despues.GetProperty("cantidad").GetDecimal());
        Assert.Equal("kWh", despues.GetProperty("unidad").GetString());
        Assert.Equal("FAC-700", despues.GetProperty("referencia_doc").GetString());
        Assert.Equal("borrador", despues.GetProperty("estado").GetString());
    }

    [Fact]
    public async Task UnaCreacionRechazadaNoQuedaEnElHistorial()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        await CrearAsync(admin, periodo, instalacion, 2, 100m, "kWh", "FAC-701");

        var repetido = await admin.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = instalacion, periodoId = periodo, categoriaId = 2,
            fechaInicio = $"{AnioActual}-05-01", fechaFin = $"{AnioActual}-05-31",
            cantidad = 100m, unidad = "kWh", referenciaDoc = "FAC-701",
        });
        Assert.False(repetido.IsSuccessStatusCode);

        var todo = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/auditoria?entidad=registro_actividad"))
            .GetProperty("elementos");
        Assert.Single(todo.EnumerateArray(), e => e.GetProperty("accion").GetString() == "crear");
    }

    [Fact]
    public async Task CalcularQuedaEnElHistorialConElResumen()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        await CrearAsync(admin, periodo, instalacion, 2, 1000m, "kWh");
        await CrearAsync(admin, periodo, instalacion, 2, 2000m, "kWh");
        (await admin.PostAsync($"/api/v1/periodos/{periodo}/calcular", null)).EnsureSuccessStatusCode();

        var total = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/dashboard/resumen?periodo={periodo}"))
            .GetProperty("totalTCo2e").GetDecimal();
        var historial = await HistorialAsync(admin, "periodo", periodo);

        var entrada = Assert.Single(historial.EnumerateArray(), e => e.GetProperty("accion").GetString() == "calcular");
        var despues = entrada.GetProperty("despues");
        Assert.Equal(2, despues.GetProperty("calculados").GetInt32());
        Assert.Equal(0, despues.GetProperty("sin_factor").GetInt32());
        Assert.Equal(0, despues.GetProperty("errores").GetInt32());
        Assert.Equal(total, despues.GetProperty("total_tco2e").GetDecimal());
        Assert.Equal("Admin de prueba", entrada.GetProperty("usuario").GetProperty("nombre").GetString());
    }

    [Fact]
    public async Task UnCalculoRechazadoNoQuedaEnElHistorial()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, _) = await DatosAsync(admin);
        (await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/cerrar", new { aceptarAdvertencias = true })).EnsureSuccessStatusCode();

        Assert.False((await admin.PostAsync($"/api/v1/periodos/{periodo}/calcular", null)).IsSuccessStatusCode);

        var historial = await HistorialAsync(admin, "periodo", periodo);
        Assert.DoesNotContain(historial.EnumerateArray(), e => e.GetProperty("accion").GetString() == "calcular");
    }
}
