using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

// SPEC-reglas-asignacion.md: reglas de facturas (CRUD, permisos, auditoría) y prueba con un XML.
[Collection(ColeccionApi.Nombre)]
public class ReglasTests(ApiConBaseDePrueba api)
{
    private const int Electricidad = 2;
    private const string Electrica = "76111111-6";
    private sealed record Item(long Id, string Nombre);

    private static string MuestraBase64(string nombre) => Convert.ToBase64String(File.ReadAllBytes(
        Path.Combine(AppContext.BaseDirectory, "Muestras", "dte", nombre)));

    private static async Task<JsonElement> ProbarAsync(HttpClient c, string muestra = "factura-electricidad.xml")
    {
        var r = await c.PostAsJsonAsync("/api/v1/reglas/probar", new { archivo = muestra, contenidoBase64 = MuestraBase64(muestra) });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> ReglaProveedorAsync(HttpClient c, object datos) =>
        c.PostAsJsonAsync("/api/v1/reglas/proveedores", datos);

    private static async Task<long> CrearInstalacionAsync(HttpClient c, string nombre)
    {
        var r = await c.PostAsJsonAsync("/api/v1/instalaciones", new { nombre, pais = "CL" });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<Item>())!.Id;
    }

    private static string Codigo(HttpResponseMessage r) =>
        r.Content.ReadFromJsonAsync<JsonElement>().Result.GetProperty("codigo").GetString()!;

    [Fact]
    public void LasMuestrasSeCopianALaSalida() => Assert.NotEmpty(MuestraBase64("factura-electricidad.xml"));

    [Fact]
    public async Task ProbarMuestraLoQueFaltaYLuegoElRegistro()
    {
        var admin = await api.CuentaNuevaAsync();

        // Sin reglas: la factura queda pendiente por falta de regla del proveedor.
        var sinReglas = (await ProbarAsync(admin)).GetProperty("documentos")[0];
        Assert.Equal("76111111-6/33/1001", sinReglas.GetProperty("clave").GetString());
        Assert.Equal("CLI-0045871", sinReglas.GetProperty("receptor").GetProperty("codigoInterno").GetString());
        Assert.Equal("sin_regla_proveedor", sinReglas.GetProperty("pendientes")[0].GetProperty("codigo").GetString());
        Assert.Equal(0, sinReglas.GetProperty("registros").GetArrayLength());

        // Regla del proveedor: la cuenta nueva tiene una sola instalación, así que se usa esa.
        var r = await ReglaProveedorAsync(admin, new
        {
            rutEmisor = "76.111.111-6", nombre = "Distribuidora Eléctrica", itemContiene = "ENERGÍA activa", categoriaId = Electricidad,
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var conRegla = (await ProbarAsync(admin)).GetProperty("documentos")[0];
        Assert.Equal(0, conRegla.GetProperty("pendientes").GetArrayLength());
        var registro = conRegla.GetProperty("registros")[0];
        Assert.Equal(1234.5m, registro.GetProperty("cantidad").GetDecimal());
        Assert.Equal("kwh", registro.GetProperty("unidad").GetString());
        Assert.Equal("unica", registro.GetProperty("origenInstalacion").GetString());
        Assert.Equal("Electricidad adquirida", registro.GetProperty("categoria").GetString());
        Assert.Equal("Cargo fijo mensual", conRegla.GetProperty("ignorados")[0].GetProperty("nombre").GetString());

        // Con dos instalaciones hace falta la regla por N.º de cliente.
        var planta = await CrearInstalacionAsync(admin, "Planta Norte");
        Assert.Equal("sin_instalacion",
            (await ProbarAsync(admin)).GetProperty("documentos")[0].GetProperty("pendientes")[0].GetProperty("codigo").GetString());
        (await admin.PostAsJsonAsync("/api/v1/reglas/instalaciones", new
        {
            campo = "codigo_cliente", valor = "cli-0045871", rutEmisor = Electrica, instalacionId = planta,
        })).EnsureSuccessStatusCode();
        var final = (await ProbarAsync(admin)).GetProperty("documentos")[0].GetProperty("registros")[0];
        Assert.Equal(planta, final.GetProperty("instalacionId").GetInt64());
        Assert.Equal("Planta Norte", final.GetProperty("instalacion").GetString());

        // Probar no guarda nada.
        var periodos = await admin.GetFromJsonAsync<List<JsonElement>>("/api/v1/periodos");
        foreach (var p in periodos!)
            Assert.Empty((await admin.GetFromJsonAsync<List<JsonElement>>($"/api/v1/registros?periodo={p.GetProperty("id").GetInt64()}"))!);
    }

    [Fact]
    public async Task ListarDevuelveLasReglasNormalizadas()
    {
        var admin = await api.CuentaNuevaAsync();
        var planta = await CrearInstalacionAsync(admin, "Planta Norte");
        (await ReglaProveedorAsync(admin, new
        {
            rutEmisor = "76111111-6", itemContiene = "  Energía   ACTIVA ", categoriaId = Electricidad, unidad = "KWH", instalacionId = planta,
        })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/v1/reglas/instalaciones",
            new { campo = "direccion", valor = "Ñipas", instalacionId = planta })).EnsureSuccessStatusCode();

        var reglas = await admin.GetFromJsonAsync<JsonElement>("/api/v1/reglas");
        var proveedor = reglas.GetProperty("proveedores")[0];
        Assert.Equal("energia activa", proveedor.GetProperty("itemContiene").GetString());
        Assert.Equal("kwh", proveedor.GetProperty("unidad").GetString());
        Assert.Equal("Planta Norte", proveedor.GetProperty("instalacion").GetString());
        var instalacion = reglas.GetProperty("instalaciones")[0];
        Assert.Equal("nipas", instalacion.GetProperty("valor").GetString());
        Assert.Equal(JsonValueKind.Null, instalacion.GetProperty("rutEmisor").ValueKind);
    }

    [Fact]
    public async Task ValidaLosDatosDeLasReglas()
    {
        var admin = await api.CuentaNuevaAsync();
        var otra = await api.CuentaNuevaAsync();
        var ajena = (await otra.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0].Id;

        async Task Rechaza(string ruta, object datos, HttpStatusCode estado = HttpStatusCode.BadRequest) =>
            Assert.Equal(estado, (await admin.PostAsJsonAsync(ruta, datos)).StatusCode);

        await Rechaza("/api/v1/reglas/proveedores", new { rutEmisor = "76111111-5", categoriaId = Electricidad });
        await Rechaza("/api/v1/reglas/proveedores", new { rutEmisor = Electrica, categoriaId = 999 });
        await Rechaza("/api/v1/reglas/proveedores", new { rutEmisor = Electrica });
        await Rechaza("/api/v1/reglas/proveedores", new { rutEmisor = Electrica, categoriaId = Electricidad, unidad = "barriles" });
        await Rechaza("/api/v1/reglas/proveedores", new { rutEmisor = Electrica, categoriaId = Electricidad, instalacionId = ajena });
        await Rechaza("/api/v1/reglas/instalaciones", new { campo = "otro", valor = "x", instalacionId = ajena });
        await Rechaza("/api/v1/reglas/instalaciones", new { campo = "codigo_cliente", valor = "CLI-1", instalacionId = ajena });
        await Rechaza("/api/v1/reglas/instalaciones", new { campo = "direccion", valor = "ab", instalacionId = ajena });

        (await ReglaProveedorAsync(admin, new { rutEmisor = Electrica, categoriaId = Electricidad })).EnsureSuccessStatusCode();
        var duplicada = await ReglaProveedorAsync(admin, new { rutEmisor = "76.111.111-6", categoriaId = 1 });
        Assert.Equal(HttpStatusCode.Conflict, duplicada.StatusCode);
        Assert.Equal("regla_duplicada", Codigo(duplicada));
    }

    [Theory]
    [InlineData("analista")]
    [InlineData("revisor")]
    [InlineData("auditor")]
    public async Task SoloElAdministradorUsaLasReglas(string rol)
    {
        var admin = await api.CuentaNuevaAsync();
        var otro = await api.UsuarioAsync(admin, rol);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetAsync("/api/v1/reglas")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await ReglaProveedorAsync(otro, new { rutEmisor = Electrica, categoriaId = Electricidad })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.PostAsJsonAsync("/api/v1/reglas/probar",
            new { archivo = "x.xml", contenidoBase64 = MuestraBase64("factura-electricidad.xml") })).StatusCode);
    }

    [Fact]
    public async Task UnaOrganizacionNoVeNiTocaReglasDeOtra()
    {
        var adminA = await api.CuentaNuevaAsync();
        var adminB = await api.CuentaNuevaAsync();
        var r = await ReglaProveedorAsync(adminA, new { rutEmisor = Electrica, categoriaId = Electricidad });
        var id = (await r.Content.ReadFromJsonAsync<Item>())!.Id;

        Assert.Equal(0, (await adminB.GetFromJsonAsync<JsonElement>("/api/v1/reglas")).GetProperty("proveedores").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.PutAsJsonAsync($"/api/v1/reglas/proveedores/{id}",
            new { rutEmisor = Electrica, categoriaId = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.DeleteAsync($"/api/v1/reglas/proveedores/{id}")).StatusCode);
        // La regla de A no le sirve a B.
        Assert.Equal("sin_regla_proveedor", (await ProbarAsync(adminB)).GetProperty("documentos")[0]
            .GetProperty("pendientes")[0].GetProperty("codigo").GetString());
    }

    [Fact]
    public async Task EditarYEliminarQuedanEnElHistorial()
    {
        var admin = await api.CuentaNuevaAsync();
        var planta = await CrearInstalacionAsync(admin, "Planta Norte");
        var r = await admin.PostAsJsonAsync("/api/v1/reglas/instalaciones",
            new { campo = "codigo_cliente", valor = "CLI-1", instalacionId = planta });
        var id = (await r.Content.ReadFromJsonAsync<Item>())!.Id;

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/v1/reglas/instalaciones/{id}",
            new { campo = "codigo_cliente", valor = "CLI-2", instalacionId = planta })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/reglas/instalaciones/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/v1/reglas/instalaciones/{id}")).StatusCode);

        var historial = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/auditoria?entidad=regla_instalacion&id={id}");
        Assert.Equal(["eliminar", "editar", "crear"],
            historial.GetProperty("elementos").EnumerateArray().Select(e => e.GetProperty("accion").GetString()));
    }

    [Fact]
    public async Task NoSeEliminaUnaInstalacionUsadaPorReglas()
    {
        var admin = await api.CuentaNuevaAsync();
        var planta = await CrearInstalacionAsync(admin, "Planta Norte");
        (await ReglaProveedorAsync(admin, new { rutEmisor = Electrica, categoriaId = Electricidad, instalacionId = planta })).EnsureSuccessStatusCode();

        var r = await admin.DeleteAsync($"/api/v1/instalaciones/{planta}");
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("tiene_reglas", Codigo(r));
    }

    [Fact]
    public async Task ProbarConAlgoQueNoEsUnDte()
    {
        var admin = await api.CuentaNuevaAsync();
        var r = await admin.PostAsJsonAsync("/api/v1/reglas/probar",
            new { archivo = "factura.pdf", contenidoBase64 = Convert.ToBase64String("%PDF-1.7"u8.ToArray()) });
        var cuerpo = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, cuerpo.GetProperty("documentos").GetArrayLength());
        Assert.Equal("no_es_xml", cuerpo.GetProperty("errores")[0].GetProperty("codigo").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/reglas/probar",
            new { archivo = "x", contenidoBase64 = "no es base64!" })).StatusCode);
    }
}
