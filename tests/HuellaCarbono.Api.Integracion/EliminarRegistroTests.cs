using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

[Collection(ColeccionApi.Nombre)]
public class EliminarRegistroTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio);
    private sealed record RegistroLeido(long Id, decimal? KgCo2e);

    private static int AnioActual => DateTime.UtcNow.Year;

    private static async Task<(long Periodo, long Instalacion)> DatosAsync(HttpClient c)
    {
        var periodo = (await c.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual);
        var instalacion = (await c.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0];
        return (periodo.Id, instalacion.Id);
    }

    private static async Task<long> CrearAsync(HttpClient c, long periodo, long instalacion, decimal kwh, string? documento = null)
    {
        var r = await c.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = instalacion,
            periodoId = periodo,
            categoriaId = 2, // Electricidad, con factor para Chile
            fechaInicio = $"{AnioActual}-04-01",
            fechaFin = $"{AnioActual}-04-30",
            cantidad = kwh,
            unidad = "kWh",
            referenciaDoc = documento,
        });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private static async Task<decimal> TotalAsync(HttpClient c, long periodo) =>
        (await c.GetFromJsonAsync<JsonElement>($"/api/v1/dashboard/resumen?periodo={periodo}")).GetProperty("totalTCo2e").GetDecimal();

    [Fact]
    public async Task AlEliminarElTotalDejaDeIncluirlo()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        var queda = await CrearAsync(admin, periodo, instalacion, 1000m);
        var borrar = await CrearAsync(admin, periodo, instalacion, 3000m);
        (await admin.PostAsync($"/api/v1/periodos/{periodo}/calcular", null)).EnsureSuccessStatusCode();

        var registros = (await admin.GetFromJsonAsync<List<RegistroLeido>>($"/api/v1/registros?periodo={periodo}"))!;
        var kgQueda = registros.Single(r => r.Id == queda).KgCo2e!.Value;
        var kgBorrado = registros.Single(r => r.Id == borrar).KgCo2e!.Value;

        var r = await admin.DeleteAsync($"/api/v1/registros/{borrar}");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(kgBorrado, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("kgDescontados").GetDecimal());
        Assert.Equal(Math.Round(kgQueda / 1000m, 3), await TotalAsync(admin, periodo));
        Assert.DoesNotContain(await admin.GetFromJsonAsync<List<RegistroLeido>>($"/api/v1/registros?periodo={periodo}") ?? [],
            x => x.Id == borrar);
    }

    [Fact]
    public async Task SeLiberaLaFacturaDelRegistroEliminado()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        var id = await CrearAsync(admin, periodo, instalacion, 100m, "FAC-900");

        (await admin.DeleteAsync($"/api/v1/registros/{id}")).EnsureSuccessStatusCode();

        await CrearAsync(admin, periodo, instalacion, 100m, "FAC-900");
    }

    [Fact]
    public async Task NoSeEliminaEnUnPeriodoCerrado()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        var id = await CrearAsync(admin, periodo, instalacion, 100m);
        (await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/cerrar", new { aceptarAdvertencias = true })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/v1/registros/{id}")).StatusCode);
    }

    [Theory]
    [InlineData("revisor", HttpStatusCode.Forbidden)]
    [InlineData("auditor", HttpStatusCode.Forbidden)]
    [InlineData("analista", HttpStatusCode.OK)]
    public async Task EliminanAdminYAnalista(string rol, HttpStatusCode esperado)
    {
        var admin = await api.CuentaNuevaAsync();
        var usuario = await api.UsuarioAsync(admin, rol);
        var (periodo, instalacion) = await DatosAsync(admin);
        var id = await CrearAsync(admin, periodo, instalacion, 100m);

        Assert.Equal(esperado, (await usuario.DeleteAsync($"/api/v1/registros/{id}")).StatusCode);
    }

    [Fact]
    public async Task OtraOrganizacionNoPuedeEliminarlo()
    {
        var duena = await api.CuentaNuevaAsync();
        var otra = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(duena);
        var id = await CrearAsync(duena, periodo, instalacion, 100m);

        Assert.Equal(HttpStatusCode.NotFound, (await otra.DeleteAsync($"/api/v1/registros/{id}")).StatusCode);
        Assert.Contains(await duena.GetFromJsonAsync<List<RegistroLeido>>($"/api/v1/registros?periodo={periodo}") ?? [],
            x => x.Id == id);
    }

    [Fact]
    public async Task LaEliminacionQuedaEnElHistorialConElRegistroCompleto()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        var id = await CrearAsync(admin, periodo, instalacion, 250m, "FAC-901");
        (await admin.DeleteAsync($"/api/v1/registros/{id}")).EnsureSuccessStatusCode();

        var historial = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/auditoria?entidad=registro_actividad&id={id}");

        var entrada = historial.GetProperty("elementos")[0];
        Assert.Equal("eliminar", entrada.GetProperty("accion").GetString());
        Assert.Equal("FAC-901", entrada.GetProperty("antes").GetProperty("referencia_doc").GetString());
        Assert.Equal(250m, entrada.GetProperty("antes").GetProperty("cantidad").GetDecimal());
    }
}
