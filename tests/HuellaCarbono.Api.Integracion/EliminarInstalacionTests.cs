using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

[Collection(ColeccionApi.Nombre)]
public class EliminarInstalacionTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio, string? Nombre);

    private static async Task<long> CrearInstalacionAsync(HttpClient c, string nombre = "Bodega norte")
    {
        var r = await c.PostAsJsonAsync("/api/v1/instalaciones", new { nombre, tipo = "Bodega", pais = "CL", region = "CL" });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private static async Task<List<Item>> InstalacionesAsync(HttpClient c) =>
        (await c.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))!;

    [Fact]
    public async Task SeEliminaUnaInstalacionSinRegistros()
    {
        var admin = await api.CuentaNuevaAsync();
        var id = await CrearInstalacionAsync(admin);

        var r = await admin.DeleteAsync($"/api/v1/instalaciones/{id}");

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.DoesNotContain(await InstalacionesAsync(admin), i => i.Id == id);
    }

    [Fact]
    public async Task NoSeEliminaSiTieneRegistros()
    {
        var admin = await api.CuentaNuevaAsync();
        var id = await CrearInstalacionAsync(admin);
        var anio = DateTime.UtcNow.Year;
        var periodo = (await admin.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == anio);
        (await admin.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = id, periodoId = periodo.Id, categoriaId = 2,
            fechaInicio = $"{anio}-04-01", fechaFin = $"{anio}-04-30", cantidad = 10m, unidad = "kWh",
        })).EnsureSuccessStatusCode();

        var r = await admin.DeleteAsync($"/api/v1/instalaciones/{id}");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("tiene_registros", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());
        Assert.Contains(await InstalacionesAsync(admin), i => i.Id == id);
    }

    [Fact]
    public async Task OtraOrganizacionNoPuedeEliminarla()
    {
        var duena = await api.CuentaNuevaAsync();
        var otra = await api.CuentaNuevaAsync();
        var id = await CrearInstalacionAsync(duena);

        Assert.Equal(HttpStatusCode.NotFound, (await otra.DeleteAsync($"/api/v1/instalaciones/{id}")).StatusCode);
        Assert.Contains(await InstalacionesAsync(duena), i => i.Id == id);
    }

    [Theory]
    [InlineData("analista")]
    [InlineData("revisor")]
    [InlineData("auditor")]
    public async Task SoloElAdminElimina(string rol)
    {
        var admin = await api.CuentaNuevaAsync();
        var usuario = await api.UsuarioAsync(admin, rol);
        var id = await CrearInstalacionAsync(admin);

        Assert.Equal(HttpStatusCode.Forbidden, (await usuario.DeleteAsync($"/api/v1/instalaciones/{id}")).StatusCode);
    }

    [Fact]
    public async Task LaEliminacionQuedaEnElHistorial()
    {
        var admin = await api.CuentaNuevaAsync();
        var id = await CrearInstalacionAsync(admin, "Planta sur");
        (await admin.DeleteAsync($"/api/v1/instalaciones/{id}")).EnsureSuccessStatusCode();

        var historial = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/auditoria?entidad=instalacion&id={id}"))
            .GetProperty("elementos");

        var entrada = historial[0];
        Assert.Equal("eliminar", entrada.GetProperty("accion").GetString());
        Assert.Equal("Planta sur", entrada.GetProperty("antes").GetProperty("nombre").GetString());
    }
}
