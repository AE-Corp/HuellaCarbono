using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

// Flujo de revisión: borrador → revisado → aprobado, y devolver a borrador con motivo. Solo el revisor.
[Collection(ColeccionApi.Nombre)]
public class TransicionRegistroTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio);
    private sealed record RegistroLeido(long Id, string Estado);

    private static int AnioActual => DateTime.UtcNow.Year;

    private static async Task<(long Periodo, long Instalacion)> DatosAsync(HttpClient c)
    {
        var periodo = (await c.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual);
        var instalacion = (await c.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0];
        return (periodo.Id, instalacion.Id);
    }

    private static object Datos(long periodo, long instalacion, decimal kwh) => new
    {
        instalacionId = instalacion,
        periodoId = periodo,
        categoriaId = 2,
        fechaInicio = $"{AnioActual}-05-01",
        fechaFin = $"{AnioActual}-05-31",
        cantidad = kwh,
        unidad = "kWh",
    };

    private static async Task<long> CrearAsync(HttpClient c, long periodo, long instalacion)
    {
        var r = await c.PostAsJsonAsync("/api/v1/registros", Datos(periodo, instalacion, 100m));
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private static Task<HttpResponseMessage> TransicionAsync(HttpClient c, long id, string estado, string? motivo = null) =>
        c.PostAsJsonAsync($"/api/v1/registros/{id}/transicion", new { estado, motivo });

    private static async Task<string> EstadoAsync(HttpClient c, long periodo, long id) =>
        (await c.GetFromJsonAsync<List<RegistroLeido>>($"/api/v1/registros?periodo={periodo}"))!.Single(r => r.Id == id).Estado;

    // Organización con un registro en borrador y un revisor listo para usar.
    private async Task<(HttpClient Admin, HttpClient Revisor, long Periodo, long Instalacion, long Id)> EscenarioAsync()
    {
        var admin = await api.CuentaNuevaAsync();
        var revisor = await api.UsuarioAsync(admin, "revisor");
        var (periodo, instalacion) = await DatosAsync(admin);
        var id = await CrearAsync(admin, periodo, instalacion);
        return (admin, revisor, periodo, instalacion, id);
    }

    [Fact]
    public async Task ElRevisorRevisaYApruebaUnRegistro()
    {
        var (admin, revisor, periodo, _, id) = await EscenarioAsync();

        var r = await TransicionAsync(revisor, id, "revisado");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("revisado", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("estado").GetString());
        Assert.Equal("revisado", await EstadoAsync(admin, periodo, id));

        Assert.Equal(HttpStatusCode.OK, (await TransicionAsync(revisor, id, "aprobado")).StatusCode);
        Assert.Equal("aprobado", await EstadoAsync(admin, periodo, id));
    }

    [Fact]
    public async Task NoSeApruebaSinRevisarAntes()
    {
        var (_, revisor, _, _, id) = await EscenarioAsync();

        var r = await TransicionAsync(revisor, id, "aprobado");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("transicion_invalida", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("analista")]
    [InlineData("auditor")]
    public async Task SoloElRevisorCambiaElEstado(string rol)
    {
        var (admin, _, periodo, _, id) = await EscenarioAsync();
        var usuario = rol == "admin" ? admin : await api.UsuarioAsync(admin, rol);

        Assert.Equal(HttpStatusCode.Forbidden, (await TransicionAsync(usuario, id, "revisado")).StatusCode);
        Assert.Equal("borrador", await EstadoAsync(admin, periodo, id));
    }

    [Fact]
    public async Task DevolverExigeMotivo()
    {
        var (admin, revisor, periodo, _, id) = await EscenarioAsync();
        (await TransicionAsync(revisor, id, "revisado")).EnsureSuccessStatusCode();

        var sinMotivo = await TransicionAsync(revisor, id, "borrador", "  ");

        Assert.Equal(HttpStatusCode.BadRequest, sinMotivo.StatusCode);
        Assert.Equal("revisado", await EstadoAsync(admin, periodo, id));
    }

    [Fact]
    public async Task UnRegistroAprobadoSeDevuelveABorradorYVuelveASerEditable()
    {
        var (admin, revisor, periodo, instalacion, id) = await EscenarioAsync();
        (await TransicionAsync(revisor, id, "revisado")).EnsureSuccessStatusCode();
        (await TransicionAsync(revisor, id, "aprobado")).EnsureSuccessStatusCode();

        // Aprobado: no se edita ni se elimina.
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PutAsJsonAsync($"/api/v1/registros/{id}", Datos(periodo, instalacion, 200m))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/v1/registros/{id}")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await TransicionAsync(revisor, id, "borrador", "La factura es de junio")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PutAsJsonAsync($"/api/v1/registros/{id}", Datos(periodo, instalacion, 200m))).StatusCode);
    }

    [Fact]
    public async Task EditarUnRegistroRevisadoLoDevuelveABorrador()
    {
        var (admin, revisor, periodo, instalacion, id) = await EscenarioAsync();
        (await TransicionAsync(revisor, id, "revisado")).EnsureSuccessStatusCode();

        (await admin.PutAsJsonAsync($"/api/v1/registros/{id}", Datos(periodo, instalacion, 300m))).EnsureSuccessStatusCode();

        Assert.Equal("borrador", await EstadoAsync(admin, periodo, id));
    }

    [Fact]
    public async Task NoSeCambiaElEstadoEnUnPeriodoCerrado()
    {
        var (admin, revisor, periodo, _, id) = await EscenarioAsync();
        (await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/cerrar", new { aceptarAdvertencias = true }))
            .EnsureSuccessStatusCode();

        var r = await TransicionAsync(revisor, id, "revisado");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("periodo_bloqueado", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());
    }

    [Fact]
    public async Task UnRevisorDeOtraOrganizacionNoLoVe()
    {
        var (_, _, _, _, id) = await EscenarioAsync();
        var otraOrg = await api.CuentaNuevaAsync();
        var revisorAjeno = await api.UsuarioAsync(otraOrg, "revisor");

        Assert.Equal(HttpStatusCode.NotFound, (await TransicionAsync(revisorAjeno, id, "revisado")).StatusCode);
    }

    [Fact]
    public async Task CadaTransicionQuedaEnElHistorialConEstadosYMotivo()
    {
        var (admin, revisor, _, _, id) = await EscenarioAsync();
        (await TransicionAsync(revisor, id, "revisado")).EnsureSuccessStatusCode();
        (await TransicionAsync(revisor, id, "borrador", "Falta la factura")).EnsureSuccessStatusCode();

        var historial = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/auditoria?entidad=registro_actividad&id={id}");
        var elementos = historial.GetProperty("elementos");

        // Del más reciente al más antiguo: devolver, revisar, crear.
        var devolver = elementos[0];
        Assert.Equal("devolver", devolver.GetProperty("accion").GetString());
        Assert.Equal("revisado", devolver.GetProperty("antes").GetProperty("estado").GetString());
        Assert.Equal("borrador", devolver.GetProperty("despues").GetProperty("estado").GetString());
        Assert.Equal("Falta la factura", devolver.GetProperty("despues").GetProperty("motivo").GetString());
        Assert.StartsWith("Usuario revisor", devolver.GetProperty("usuario").GetProperty("nombre").GetString());

        var revisar = elementos[1];
        Assert.Equal("revisar", revisar.GetProperty("accion").GetString());
        Assert.Equal("borrador", revisar.GetProperty("antes").GetProperty("estado").GetString());
        Assert.Equal("revisado", revisar.GetProperty("despues").GetProperty("estado").GetString());
    }
}
