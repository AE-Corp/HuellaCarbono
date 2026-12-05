using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

// GET /registros/{id}/trazabilidad: factor y fuente que usó el cálculo vigente de un registro.
[Collection(ColeccionApi.Nombre)]
public class TrazabilidadTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio);

    private const int Electricidad = 2;
    private static int AnioActual => DateTime.UtcNow.Year;

    private static async Task<(long Registro, long Periodo)> RegistroAsync(HttpClient c, decimal kwh = 1000m)
    {
        var periodo = (await c.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual);
        var instalacion = (await c.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0];
        var r = await c.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = instalacion.Id,
            periodoId = periodo.Id,
            categoriaId = Electricidad,
            fechaInicio = $"{AnioActual}-03-01",
            fechaFin = $"{AnioActual}-03-31",
            cantidad = kwh,
            unidad = "kWh",
            referenciaDoc = "FAC-T5",
        });
        r.EnsureSuccessStatusCode();
        return ((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64(), periodo.Id);
    }

    private static async Task CalcularAsync(HttpClient c, long periodo) =>
        (await c.PostAsync($"/api/v1/periodos/{periodo}/calcular", null)).EnsureSuccessStatusCode();

    private static async Task<JsonElement> TrazabilidadAsync(HttpClient c, long registro) =>
        await c.GetFromJsonAsync<JsonElement>($"/api/v1/registros/{registro}/trazabilidad");

    [Fact]
    public async Task UnRegistroCalculadoMuestraFactorYFuenteConEnlace()
    {
        var admin = await api.CuentaNuevaAsync("CL");
        var (registro, periodo) = await RegistroAsync(admin);
        await CalcularAsync(admin, periodo);

        var t = await TrazabilidadAsync(admin, registro);

        var calculo = t.GetProperty("calculo");
        var factor = t.GetProperty("factor");
        var fuente = t.GetProperty("fuente");
        Assert.Equal(1000m, calculo.GetProperty("cantidadNormalizada").GetDecimal());
        // kg CO2e = cantidad normalizada × factor (el cálculo guarda 4 decimales)
        Assert.Equal(Math.Round(1000m * factor.GetProperty("kgCo2e").GetDecimal(), 4),
            calculo.GetProperty("kgCo2e").GetDecimal());
        Assert.Equal("CL", factor.GetProperty("region").GetString());
        Assert.Equal("kwh", factor.GetProperty("unidad").GetString());
        Assert.False(factor.GetProperty("propio").GetBoolean());
        Assert.StartsWith("https://", fuente.GetProperty("url").GetString());
        Assert.False(fuente.GetProperty("sinVerificar").GetBoolean());

        // Coincide con la emisión que muestra la tabla de registros.
        var fila = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/registros?periodo={periodo}"))
            .EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == registro);
        Assert.Equal(fila.GetProperty("kgCo2e").GetDecimal(), calculo.GetProperty("kgCo2e").GetDecimal());
    }

    [Fact]
    public async Task UnRegistroSinCalcularNoTieneFactor()
    {
        var admin = await api.CuentaNuevaAsync();
        var (registro, _) = await RegistroAsync(admin);

        var t = await TrazabilidadAsync(admin, registro);

        Assert.Equal(registro, t.GetProperty("registro").GetProperty("id").GetInt64());
        Assert.Equal(JsonValueKind.Null, t.GetProperty("calculo").ValueKind);
        Assert.Equal(JsonValueKind.Null, t.GetProperty("factor").ValueKind);
        Assert.Equal(JsonValueKind.Null, t.GetProperty("fuente").ValueKind);
    }

    [Fact]
    public async Task LosFactoresDePeruSeMarcanSinVerificar()
    {
        var admin = await api.CuentaNuevaAsync("PE");
        var (registro, periodo) = await RegistroAsync(admin);
        await CalcularAsync(admin, periodo);

        var t = await TrazabilidadAsync(admin, registro);

        Assert.Equal("PE", t.GetProperty("factor").GetProperty("region").GetString());
        var fuente = t.GetProperty("fuente");
        Assert.Equal(JsonValueKind.Null, fuente.GetProperty("url").ValueKind);
        Assert.True(fuente.GetProperty("sinVerificar").GetBoolean());
    }

    [Fact]
    public async Task UnFactorPropioSeIndicaComoPropio()
    {
        var admin = await api.CuentaNuevaAsync();
        (await admin.PostAsJsonAsync("/api/v1/factores", new
        {
            categoriaId = Electricidad,
            descripcion = "Electricidad de mi proveedor",
            unidad = "kwh",
            kgCo2e = 0.1m,
            vigenteDesde = $"{AnioActual}-01-01",
            fuente = "Certificado del proveedor eléctrico",
            fuenteAnio = AnioActual,
        })).EnsureSuccessStatusCode();
        var (registro, periodo) = await RegistroAsync(admin);
        await CalcularAsync(admin, periodo);

        var t = await TrazabilidadAsync(admin, registro);

        Assert.True(t.GetProperty("factor").GetProperty("propio").GetBoolean());
        Assert.Equal(0.1m, t.GetProperty("factor").GetProperty("kgCo2e").GetDecimal());
        Assert.Equal("Certificado del proveedor eléctrico", t.GetProperty("fuente").GetProperty("nombre").GetString());
        Assert.False(t.GetProperty("fuente").GetProperty("sinVerificar").GetBoolean());
        Assert.Equal(100m, t.GetProperty("calculo").GetProperty("kgCo2e").GetDecimal());
    }

    [Theory]
    [InlineData("analista")]
    [InlineData("revisor")]
    [InlineData("auditor")]
    public async Task TodosLosRolesPuedenVerla(string rol)
    {
        var admin = await api.CuentaNuevaAsync();
        var (registro, periodo) = await RegistroAsync(admin);
        await CalcularAsync(admin, periodo);
        var usuario = await api.UsuarioAsync(admin, rol);

        var r = await usuario.GetAsync($"/api/v1/registros/{registro}/trazabilidad");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task OtraOrganizacionNoLaVe()
    {
        var a = await api.CuentaNuevaAsync();
        var b = await api.CuentaNuevaAsync();
        var (registro, periodo) = await RegistroAsync(a);
        await CalcularAsync(a, periodo);

        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/v1/registros/{registro}/trazabilidad")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync("/api/v1/registros/999999999/trazabilidad")).StatusCode);
    }

    [Fact]
    public async Task SinSesionDevuelve401()
    {
        var r = await api.Cliente().GetAsync("/api/v1/registros/1/trazabilidad");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
