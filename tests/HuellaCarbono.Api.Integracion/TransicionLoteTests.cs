using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

// POST /registros/transicion: selección múltiple del revisor. Cada registro sigue las reglas de siempre y
// los que no pueden cambiar se informan sin impedir que cambien los demás.
[Collection(ColeccionApi.Nombre)]
public class TransicionLoteTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio);
    private sealed record RegistroLeido(long Id, string Estado);
    private sealed record Auditoria(List<JsonElement> Elementos);

    private static int AnioActual => DateTime.UtcNow.Year;

    private static async Task<List<long>> CrearAsync(HttpClient c, int cantidad)
    {
        var periodo = (await c.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual);
        var instalacion = (await c.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0];
        var ids = new List<long>();
        for (var i = 0; i < cantidad; i++)
        {
            var r = await c.PostAsJsonAsync("/api/v1/registros", new
            {
                instalacionId = instalacion.Id,
                periodoId = periodo.Id,
                categoriaId = 2,
                fechaInicio = $"{AnioActual}-05-01",
                fechaFin = $"{AnioActual}-05-31",
                cantidad = 100m + i,
                unidad = "kWh",
            });
            r.EnsureSuccessStatusCode();
            ids.Add((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64());
        }
        return ids;
    }

    private static Task<HttpResponseMessage> LoteAsync(HttpClient c, IEnumerable<long> ids, string estado, string? motivo = null) =>
        c.PostAsJsonAsync("/api/v1/registros/transicion", new { ids, estado, motivo });

    private static async Task<Dictionary<long, string>> EstadosAsync(HttpClient c)
    {
        var periodo = (await c.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual);
        return (await c.GetFromJsonAsync<List<RegistroLeido>>($"/api/v1/registros?periodo={periodo.Id}"))!
            .ToDictionary(r => r.Id, r => r.Estado);
    }

    private static List<long> Ids(JsonElement cuerpo, string propiedad) =>
        cuerpo.GetProperty(propiedad).EnumerateArray()
            .Select(e => e.ValueKind == JsonValueKind.Number ? e.GetInt64() : e.GetProperty("id").GetInt64()).ToList();

    private async Task<(HttpClient Admin, HttpClient Revisor, List<long> Ids)> EscenarioAsync(int cantidad = 3)
    {
        var admin = await api.CuentaNuevaAsync();
        var revisor = await api.UsuarioAsync(admin, "revisor");
        return (admin, revisor, await CrearAsync(admin, cantidad));
    }

    [Fact]
    public async Task ElRevisorRevisaYApruebaVariosRegistrosConSuHistorial()
    {
        var (admin, revisor, ids) = await EscenarioAsync();

        var revisados = await LoteAsync(revisor, ids, "revisado");
        Assert.Equal(HttpStatusCode.OK, revisados.StatusCode);
        var cuerpo = await revisados.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(ids, Ids(cuerpo, "cambiados"));
        Assert.Empty(Ids(cuerpo, "rechazados"));

        (await LoteAsync(revisor, ids, "aprobado")).EnsureSuccessStatusCode();
        var estados = await EstadosAsync(admin);
        Assert.All(ids, id => Assert.Equal("aprobado", estados[id]));

        // Una entrada de historial por registro y paso, como al hacerlo de a uno.
        var historial = await admin.GetFromJsonAsync<Auditoria>("/api/v1/auditoria?entidad=registro_actividad&tamano=100");
        foreach (var accion in new[] { "revisar", "aprobar" })
            Assert.Equal(ids.Order(), historial!.Elementos
                .Where(e => e.GetProperty("accion").GetString() == accion)
                .Select(e => e.GetProperty("entidadId").GetInt64()).Order());
    }

    [Fact]
    public async Task LosQueNoPuedenCambiarSeInformanSinFrenarALosDemas()
    {
        var (admin, revisor, ids) = await EscenarioAsync();
        (await LoteAsync(revisor, [ids[0]], "revisado")).EnsureSuccessStatusCode();
        var ajeno = (await CrearAsync(await api.CuentaNuevaAsync(), 1))[0];

        // Aprobar: solo el revisado puede; los borradores y el de otra organización se rechazan.
        var r = await LoteAsync(revisor, [ids[0], ids[1], ajeno], "aprobado");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var cuerpo = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal([ids[0]], Ids(cuerpo, "cambiados"));
        var rechazados = cuerpo.GetProperty("rechazados").EnumerateArray().ToDictionary(
            e => e.GetProperty("id").GetInt64(), e => e.GetProperty("codigo").GetString());
        Assert.Equal("transicion_invalida", rechazados[ids[1]]);
        Assert.Equal("no_existe", rechazados[ajeno]);

        var estados = await EstadosAsync(admin);
        Assert.Equal("aprobado", estados[ids[0]]);
        Assert.Equal("borrador", estados[ids[1]]);
        Assert.Equal("borrador", estados[ids[2]]);
    }

    [Fact]
    public async Task EnUnPeriodoCerradoNoCambiaNinguno()
    {
        var (admin, revisor, ids) = await EscenarioAsync(2);
        var periodo = (await admin.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual);
        (await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo.Id}/cerrar", new { aceptarAdvertencias = true }))
            .EnsureSuccessStatusCode();

        var cuerpo = await (await LoteAsync(revisor, ids, "revisado")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Empty(Ids(cuerpo, "cambiados"));
        Assert.All(cuerpo.GetProperty("rechazados").EnumerateArray(),
            e => Assert.Equal("periodo_bloqueado", e.GetProperty("codigo").GetString()));
    }

    [Fact]
    public async Task DevolverVariosExigeMotivo()
    {
        var (_, revisor, ids) = await EscenarioAsync(2);
        (await LoteAsync(revisor, ids, "revisado")).EnsureSuccessStatusCode();

        var sinMotivo = await LoteAsync(revisor, ids, "borrador");
        Assert.Equal(HttpStatusCode.BadRequest, sinMotivo.StatusCode);
        Assert.Equal("motivo_requerido", (await sinMotivo.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());

        var conMotivo = await LoteAsync(revisor, ids, "borrador", "Faltan las facturas de respaldo");
        Assert.Equal(ids, Ids(await conMotivo.Content.ReadFromJsonAsync<JsonElement>(), "cambiados"));
    }

    [Fact]
    public async Task LosIdsRepetidosCuentanUnaVez()
    {
        var (_, revisor, ids) = await EscenarioAsync(1);

        var cuerpo = await (await LoteAsync(revisor, [ids[0], ids[0]], "revisado")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal([ids[0]], Ids(cuerpo, "cambiados"));
        Assert.Empty(Ids(cuerpo, "rechazados"));
    }

    [Fact]
    public async Task UnaSeleccionVaciaOMuyGrandeSeRechaza()
    {
        var (_, revisor, _) = await EscenarioAsync(1);

        Assert.Equal(HttpStatusCode.BadRequest, (await LoteAsync(revisor, [], "revisado")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await LoteAsync(revisor, Enumerable.Range(1, 501).Select(i => (long)i), "revisado")).StatusCode);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("analista")]
    [InlineData("auditor")]
    public async Task SoloElRevisorPuede(string rol)
    {
        var (admin, _, ids) = await EscenarioAsync(1);
        var cliente = rol == "admin" ? admin : await api.UsuarioAsync(admin, rol);

        Assert.Equal(HttpStatusCode.Forbidden, (await LoteAsync(cliente, ids, "revisado")).StatusCode);
    }
}
