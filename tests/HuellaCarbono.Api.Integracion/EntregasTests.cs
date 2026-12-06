using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HuellaCarbono.Api.Facturas;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace HuellaCarbono.Api.Integracion;

// Panel de entregas (MAPA-facturas-automaticas.md): lista de lo recibido, archivo original y diagnóstico.
[Collection(ColeccionApi.Nombre)]
public class EntregasTests(ApiConBaseDePrueba api)
{
    private const int Electricidad = 2;

    private static byte[] Muestra(string nombre) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Muestras", "dte", nombre));

    // Otra factura del mismo proveedor (otro folio): un archivo distinto, no un reintento.
    private static byte[] Factura(int folio) =>
        Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Muestra("factura-electricidad.xml"))
            .Replace("<Folio>1001</Folio>", $"<Folio>{folio}</Folio>"));

    private Task ProcesarAsync() =>
        api.Services.GetRequiredService<ServicioProcesamiento>().ProcesarPendientesAsync(CancellationToken.None);

    private async Task<(HttpClient Herramienta, long Id)> ConexionAsync(HttpClient admin, string nombre = "ERP")
    {
        var r = await admin.PostAsJsonAsync("/api/v1/conexiones", new { nombre = $"{nombre} {Guid.NewGuid():N}"[..20] });
        var creada = await r.Content.ReadFromJsonAsync<JsonElement>();
        var herramienta = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        herramienta.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", creada.GetProperty("llave").GetString());
        return (herramienta, creada.GetProperty("id").GetInt64());
    }

    private static async Task<long> EnviarAsync(HttpClient herramienta, byte[] contenido, string tipo = "application/xml",
        string archivo = "factura.xml")
    {
        var cuerpo = new ByteArrayContent(contenido);
        cuerpo.Headers.ContentType = new MediaTypeHeaderValue(tipo);
        cuerpo.Headers.Add("X-Archivo", archivo);
        var r = await herramienta.PostAsync("/entrada/facturas", cuerpo);
        Assert.True(r.IsSuccessStatusCode || r.StatusCode == HttpStatusCode.UnprocessableEntity, $"{r.StatusCode}");
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("entregaId").GetInt64();
    }

    private static Task<HttpResponseMessage> ReglaAsync(HttpClient admin) =>
        admin.PostAsJsonAsync("/api/v1/reglas/proveedores",
            new { rutEmisor = "76111111-6", itemContiene = "energia activa", categoriaId = Electricidad });

    private static async Task<JsonElement> ListaAsync(HttpClient admin, string consulta = "") =>
        await admin.GetFromJsonAsync<JsonElement>($"/api/v1/entregas{consulta}");

    private static long[] Ids(JsonElement lista) =>
        lista.GetProperty("entregas").EnumerateArray().Select(e => e.GetProperty("id").GetInt64()).ToArray();

    [Fact]
    public async Task ListaLasEntregasConSusDocumentosRegistrosYResumen()
    {
        var admin = await api.CuentaNuevaAsync();
        (await ReglaAsync(admin)).EnsureSuccessStatusCode();
        var (herramienta, conexion) = await ConexionAsync(admin);
        var procesada = await EnviarAsync(herramienta, Factura(1001), archivo: "enero.xml");
        await ProcesarAsync();
        // Sin regla para otro proveedor: queda por asignar.
        var sinRegla = await EnviarAsync(herramienta, Encoding.Latin1.GetBytes(
            Encoding.Latin1.GetString(Factura(2002)).Replace("76111111-6", "96790240-3")), archivo: "otro.xml");
        var rechazada = await EnviarAsync(herramienta, Muestra("no-es-dte.xml"), archivo: "malo.xml");
        var pdf = await EnviarAsync(herramienta, "%PDF-1.4 demo"u8.ToArray(), "application/pdf", "factura.pdf");
        await ProcesarAsync();

        var lista = await ListaAsync(admin);
        Assert.Equal(4, lista.GetProperty("total").GetInt64());
        Assert.Equal([pdf, rechazada, sinRegla, procesada], Ids(lista));   // la más reciente primero

        var primera = lista.GetProperty("entregas").EnumerateArray().Single(e => e.GetProperty("id").GetInt64() == procesada);
        Assert.Equal(conexion, primera.GetProperty("conexionId").GetInt64());
        Assert.Equal("enero.xml", primera.GetProperty("archivo").GetString());
        var documento = Assert.Single(primera.GetProperty("documentos").EnumerateArray());
        Assert.Equal("procesado", documento.GetProperty("estado").GetString());
        Assert.Equal(1001, documento.GetProperty("folio").GetInt64());
        Assert.Equal(1, documento.GetProperty("registros").GetArrayLength());
        Assert.Contains("1 registro creado", documento.GetProperty("resultado").GetString());

        var porAsignar = lista.GetProperty("entregas").EnumerateArray().Single(e => e.GetProperty("id").GetInt64() == sinRegla)
            .GetProperty("documentos")[0];
        Assert.Equal("por_asignar", porAsignar.GetProperty("estado").GetString());
        Assert.Equal("sin_regla_proveedor", porAsignar.GetProperty("motivos")[0].GetProperty("codigo").GetString());

        var resumen = lista.GetProperty("resumen");
        Assert.Equal(4, resumen.GetProperty("todas").GetInt64());
        Assert.Equal(2, resumen.GetProperty("por_resolver").GetInt64());   // por asignar + archivo rechazado
        Assert.Equal(1, resumen.GetProperty("procesado").GetInt64());
        Assert.Equal(1, resumen.GetProperty("sin_leer").GetInt64());
        Assert.Equal(1, resumen.GetProperty("archivo_rechazado").GetInt64());

        Assert.Equal([rechazada, sinRegla], Ids(await ListaAsync(admin, "?estado=por_resolver")));
        Assert.Equal([pdf], Ids(await ListaAsync(admin, "?estado=sin_leer")));
    }

    [Fact]
    public async Task FiltraPorConexionYTextoYPagina()
    {
        var admin = await api.CuentaNuevaAsync();
        var (erp, conexionErp) = await ConexionAsync(admin, "ERP");
        var (drive, _) = await ConexionAsync(admin, "Drive");
        var a = await EnviarAsync(erp, Factura(3001), archivo: "a.xml");
        var b = await EnviarAsync(erp, Factura(3002), archivo: "b.xml");
        var c = await EnviarAsync(drive, Factura(3003), archivo: "c.xml");

        var deErp = await ListaAsync(admin, $"?conexion={conexionErp}");
        Assert.Equal([b, a], Ids(deErp));
        Assert.Equal(2, deErp.GetProperty("resumen").GetProperty("todas").GetInt64());

        Assert.Equal([c], Ids(await ListaAsync(admin, "?buscar=3003")));          // por folio
        Assert.Equal([a], Ids(await ListaAsync(admin, "?buscar=A.XML")));         // por nombre de archivo
        Assert.Empty(Ids(await ListaAsync(admin, "?buscar=%25")));                // los comodines se buscan literalmente

        var pagina2 = await ListaAsync(admin, "?tamano=2&pagina=2");
        Assert.Equal(3, pagina2.GetProperty("total").GetInt64());
        Assert.Equal([a], Ids(pagina2));
    }

    [Fact]
    public async Task UnFiltroDesconocidoEsUnError()
    {
        var admin = await api.CuentaNuevaAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/v1/entregas?estado=cualquiera")).StatusCode);
    }

    [Fact]
    public async Task ElDiagnosticoMuestraQueFaltaYQueSaldriaConLaRegla()
    {
        var admin = await api.CuentaNuevaAsync();
        var (herramienta, _) = await ConexionAsync(admin);
        var id = await EnviarAsync(herramienta, Factura(4001));

        var antes = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/entregas/{id}/diagnostico");
        var doc = antes.GetProperty("documentos")[0];
        Assert.Equal("76111111-6", doc.GetProperty("emisor").GetProperty("rut").GetString());
        Assert.Equal("sin_regla_proveedor", doc.GetProperty("pendientes")[0].GetProperty("codigo").GetString());
        Assert.Equal(0, doc.GetProperty("registros").GetArrayLength());

        (await ReglaAsync(admin)).EnsureSuccessStatusCode();
        var despues = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/entregas/{id}/diagnostico");
        Assert.Equal(1, despues.GetProperty("documentos")[0].GetProperty("registros").GetArrayLength());
    }

    [Fact]
    public async Task UnPdfNoSeDiagnosticaPeroSeDescarga()
    {
        var admin = await api.CuentaNuevaAsync();
        var (herramienta, _) = await ConexionAsync(admin);
        var contenido = "%PDF-1.4 demo"u8.ToArray();
        var id = await EnviarAsync(herramienta, contenido, "application/pdf", "boleta.pdf");

        Assert.Equal(HttpStatusCode.Conflict, (await admin.GetAsync($"/api/v1/entregas/{id}/diagnostico")).StatusCode);

        var r = await admin.GetAsync($"/api/v1/entregas/{id}/archivo");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(contenido, await r.Content.ReadAsByteArrayAsync());
        Assert.Equal("attachment", r.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("boleta.pdf", r.Content.Headers.ContentDisposition?.FileNameStar ?? r.Content.Headers.ContentDisposition?.FileName);
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task UnaOrganizacionNoVeLasEntregasDeOtra()
    {
        var admin = await api.CuentaNuevaAsync();
        var (herramienta, _) = await ConexionAsync(admin);
        var id = await EnviarAsync(herramienta, Factura(5001));
        var otra = await api.CuentaNuevaAsync();

        Assert.Equal(0, (await ListaAsync(otra)).GetProperty("total").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await otra.GetAsync($"/api/v1/entregas/{id}/archivo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otra.GetAsync($"/api/v1/entregas/{id}/diagnostico")).StatusCode);
    }

    [Theory]
    [InlineData("analista")]
    [InlineData("revisor")]
    [InlineData("auditor")]
    public async Task SoloElAdministradorVeLasEntregas(string rol)
    {
        var admin = await api.CuentaNuevaAsync();
        var (herramienta, _) = await ConexionAsync(admin);
        var id = await EnviarAsync(herramienta, Factura(6001));
        var otro = await api.UsuarioAsync(admin, rol);

        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetAsync("/api/v1/entregas")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetAsync($"/api/v1/entregas/{id}/archivo")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetAsync($"/api/v1/entregas/{id}/diagnostico")).StatusCode);
    }

    [Fact]
    public async Task ElEstadoDeLaConexionIncluyeLaUrlParaLosEjemplos()
    {
        var admin = await api.CuentaNuevaAsync();
        var (_, conexion) = await ConexionAsync(admin);
        var estado = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/conexiones/{conexion}/estado");
        Assert.EndsWith("/entrada", estado.GetProperty("urlBase").GetString());
    }
}
