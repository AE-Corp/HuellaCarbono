using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

[Collection(ColeccionApi.Nombre)]
public class CierrePeriodoTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio, bool Bloqueado);

    private static int AnioActual => DateTime.UtcNow.Year;

    // Electricidad (categoría 2) tiene factor para Chile; Bienes y servicios (3) está en USD,
    // así que un registro en kWh de esa categoría queda sin factor aplicable.
    private static async Task<(long Periodo, long Instalacion)> PeriodoAsync(HttpClient c)
    {
        var periodo = (await c.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual);
        var instalacion = (await c.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0];
        return (periodo.Id, instalacion.Id);
    }

    private static Task<HttpResponseMessage> RegistroAsync(HttpClient c, long periodo, long instalacion,
        int categoria = 2, string unidad = "kWh") =>
        c.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = instalacion,
            periodoId = periodo,
            categoriaId = categoria,
            fechaInicio = $"{AnioActual}-02-01",
            fechaFin = $"{AnioActual}-02-28",
            cantidad = 1000m,
            unidad,
        });

    private static Task<HttpResponseMessage> CerrarAsync(HttpClient c, long periodo, bool aceptar = false) =>
        c.PostAsJsonAsync($"/api/v1/periodos/{periodo}/cerrar", new { aceptarAdvertencias = aceptar });

    [Fact]
    public async Task PeriodoCalculadoSeCierraSinAdvertencias()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await PeriodoAsync(admin);
        (await RegistroAsync(admin, periodo, instalacion)).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/v1/periodos/{periodo}/calcular", null)).EnsureSuccessStatusCode();

        var diagnostico = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/periodos/{periodo}/cierre");
        Assert.Equal(0, diagnostico.GetProperty("advertencias").GetArrayLength());

        Assert.Equal(HttpStatusCode.OK, (await CerrarAsync(admin, periodo)).StatusCode);
        var cerrado = (await admin.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Id == periodo);
        Assert.True(cerrado.Bloqueado);
    }

    [Fact]
    public async Task ConPendientesHayQueAceptarLasAdvertencias()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await PeriodoAsync(admin);
        (await RegistroAsync(admin, periodo, instalacion)).EnsureSuccessStatusCode();                      // sin calcular
        (await RegistroAsync(admin, periodo, instalacion, categoria: 3, unidad: "kWh")).EnsureSuccessStatusCode(); // sin factor

        var diagnostico = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/periodos/{periodo}/cierre");
        Assert.Equal(2, diagnostico.GetProperty("sinCalcular").GetInt32());
        Assert.Equal(1, diagnostico.GetProperty("sinFactor").GetInt32());
        Assert.Equal(2, diagnostico.GetProperty("advertencias").GetArrayLength());

        var sinAceptar = await CerrarAsync(admin, periodo);
        Assert.Equal(HttpStatusCode.Conflict, sinAceptar.StatusCode);
        Assert.Equal("advertencias", (await sinAceptar.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());

        Assert.Equal(HttpStatusCode.OK, (await CerrarAsync(admin, periodo, aceptar: true)).StatusCode);
    }

    [Fact]
    public async Task PeriodoCerradoNoAdmiteRegistrosNiCalculos()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await PeriodoAsync(admin);
        (await CerrarAsync(admin, periodo, aceptar: true)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Conflict, (await RegistroAsync(admin, periodo, instalacion)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/v1/periodos/{periodo}/calcular", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await CerrarAsync(admin, periodo, aceptar: true)).StatusCode);
    }

    [Fact]
    public async Task ReabrirExigeMotivoYPermiteVolverARegistrar()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await PeriodoAsync(admin);
        (await CerrarAsync(admin, periodo, aceptar: true)).EnsureSuccessStatusCode();

        var sinMotivo = await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/reabrir", new { motivo = "" });
        Assert.Equal(HttpStatusCode.BadRequest, sinMotivo.StatusCode);

        var r = await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/reabrir", new { motivo = "Falta la factura de diciembre" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await RegistroAsync(admin, periodo, instalacion)).StatusCode);

        var otraVez = await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/reabrir", new { motivo = "Otra vez" });
        Assert.Equal(HttpStatusCode.Conflict, otraVez.StatusCode);
    }

    [Theory]
    [InlineData("analista")]
    [InlineData("revisor")]
    [InlineData("auditor")]
    public async Task SoloElAdminCierraYReabre(string rol)
    {
        var admin = await api.CuentaNuevaAsync();
        var usuario = await api.UsuarioAsync(admin, rol);
        var (periodo, _) = await PeriodoAsync(admin);

        Assert.Equal(HttpStatusCode.Forbidden, (await CerrarAsync(usuario, periodo, aceptar: true)).StatusCode);

        (await CerrarAsync(admin, periodo, aceptar: true)).EnsureSuccessStatusCode();
        var reabrir = await usuario.PostAsJsonAsync($"/api/v1/periodos/{periodo}/reabrir", new { motivo = "Quiero editar" });
        Assert.Equal(HttpStatusCode.Forbidden, reabrir.StatusCode);
    }

    [Fact]
    public async Task OtraOrganizacionNoPuedeCerrarElPeriodo()
    {
        var duena = await api.CuentaNuevaAsync();
        var otra = await api.CuentaNuevaAsync();
        var (periodo, _) = await PeriodoAsync(duena);

        Assert.Equal(HttpStatusCode.NotFound, (await CerrarAsync(otra, periodo, aceptar: true)).StatusCode);
        Assert.False((await duena.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Id == periodo).Bloqueado);
    }

    [Fact]
    public async Task CierreYReaperturaQuedanEnElHistorial()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, _) = await PeriodoAsync(admin);
        (await CerrarAsync(admin, periodo, aceptar: true)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/reabrir", new { motivo = "Corrección de datos" }))
            .EnsureSuccessStatusCode();

        var historial = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/auditoria?entidad=periodo&id={periodo}");
        var acciones = historial.GetProperty("elementos").EnumerateArray()
            .Select(e => e.GetProperty("accion").GetString()).ToList();

        Assert.Equal(["reabrir", "bloquear"], acciones.Take(2));
        var reapertura = historial.GetProperty("elementos")[0];
        Assert.Equal("Corrección de datos", reapertura.GetProperty("despues").GetProperty("motivo").GetString());
    }
}
