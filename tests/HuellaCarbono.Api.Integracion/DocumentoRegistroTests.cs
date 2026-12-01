using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

// El número de factura o documento de un registro no se repite dentro de una organización.
[Collection(ColeccionApi.Nombre)]
public class DocumentoRegistroTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio);

    private static int AnioActual => DateTime.UtcNow.Year;

    private static async Task<(long Periodo, long Instalacion)> DatosAsync(HttpClient c)
    {
        var periodo = (await c.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual);
        var instalacion = (await c.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0];
        return (periodo.Id, instalacion.Id);
    }

    private static object Registro(long periodo, long instalacion, string? documento, int categoria = 2) => new
    {
        instalacionId = instalacion,
        periodoId = periodo,
        categoriaId = categoria,
        fechaInicio = $"{AnioActual}-03-01",
        fechaFin = $"{AnioActual}-03-31",
        cantidad = 500m,
        unidad = "kWh",
        referenciaDoc = documento,
    };

    private static Task<HttpResponseMessage> CrearAsync(HttpClient c, long periodo, long instalacion, string? documento,
        int categoria = 2) =>
        c.PostAsJsonAsync("/api/v1/registros", Registro(periodo, instalacion, documento, categoria));

    private static async Task<long> IdAsync(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

    [Theory]
    [InlineData("FAC-100")]
    [InlineData("fac-100")]   // sin distinguir mayúsculas
    [InlineData("  FAC-100 ")] // ni espacios en los extremos
    public async Task NoSeRepiteLaFacturaAlCrear(string repetida)
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        (await CrearAsync(admin, periodo, instalacion, "FAC-100")).EnsureSuccessStatusCode();

        // Aunque sea otra categoría.
        var r = await CrearAsync(admin, periodo, instalacion, repetida, categoria: 3);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var cuerpo = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("documento_duplicado", cuerpo.GetProperty("codigo").GetString());
        Assert.Contains("FAC-100", cuerpo.GetProperty("mensaje").GetString());
    }

    [Fact]
    public async Task NoSeRepiteEnOtroPeriodoDeLaOrganizacion()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        var anterior = await IdAsync(await admin.PostAsJsonAsync("/api/v1/periodos", new { anio = AnioActual - 1 }));
        (await CrearAsync(admin, periodo, instalacion, "FAC-200")).EnsureSuccessStatusCode();

        var r = await admin.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = instalacion, periodoId = anterior, categoriaId = 2,
            fechaInicio = $"{AnioActual - 1}-03-01", fechaFin = $"{AnioActual - 1}-03-31",
            cantidad = 500m, unidad = "kWh", referenciaDoc = "FAC-200",
        });

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task OtraOrganizacionPuedeUsarElMismoNumero()
    {
        var a = await api.CuentaNuevaAsync();
        var b = await api.CuentaNuevaAsync();
        var (pa, ia) = await DatosAsync(a);
        var (pb, ib) = await DatosAsync(b);

        (await CrearAsync(a, pa, ia, "FAC-300")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Created, (await CrearAsync(b, pb, ib, "FAC-300")).StatusCode);
    }

    [Fact]
    public async Task SinDocumentoSePuedeRegistrarVariasVeces()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);

        Assert.Equal(HttpStatusCode.Created, (await CrearAsync(admin, periodo, instalacion, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await CrearAsync(admin, periodo, instalacion, "")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await CrearAsync(admin, periodo, instalacion, "   ")).StatusCode);
    }

    [Fact]
    public async Task AlEditarNoSePuedeUsarLaFacturaDeOtroRegistro()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        (await CrearAsync(admin, periodo, instalacion, "FAC-400")).EnsureSuccessStatusCode();
        var otro = await IdAsync(await CrearAsync(admin, periodo, instalacion, "FAC-401"));

        var aOtra = await admin.PutAsJsonAsync($"/api/v1/registros/{otro}", Registro(periodo, instalacion, "fac-400"));
        Assert.Equal(HttpStatusCode.Conflict, aOtra.StatusCode);

        // Conservar su propia factura sí está permitido.
        var mismaFactura = await admin.PutAsJsonAsync($"/api/v1/registros/{otro}", Registro(periodo, instalacion, "FAC-401"));
        Assert.Equal(HttpStatusCode.NoContent, mismaFactura.StatusCode);
    }
}
