using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HuellaCarbono.Api.Integracion;

// SPEC-recepcion-facturas.md: POST y GET /entrada/facturas.
[Collection(ColeccionApi.Nombre)]
public class RecepcionTests(ApiConBaseDePrueba api)
{
    private sealed record Documento(int Indice, string Clave, int Tipo, long Folio, string Estado);
    private sealed record Error(string Codigo, string Mensaje, int? Indice, string? Campo);
    private sealed record Entrega(long EntregaId, string Estado, bool Repetida, DateTime RecibidaEn, string Archivo,
        List<Documento> Documentos, List<Error> Errores);

    private static byte[] Muestra(string nombre) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Muestras", "dte", nombre));

    // Organización nueva con una conexión: devuelve el admin y el cliente de la herramienta (solo llave).
    private async Task<(HttpClient Admin, HttpClient Herramienta)> ConectarAsync()
    {
        var admin = await api.CuentaNuevaAsync();
        var r = await admin.PostAsJsonAsync("/api/v1/conexiones", new { nombre = "ERP " + Guid.NewGuid().ToString("N")[..6] });
        var llave = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("llave").GetString()!;
        var herramienta = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        herramienta.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", llave);
        return (admin, herramienta);
    }

    private static Task<HttpResponseMessage> EnviarCrudoAsync(HttpClient c, byte[] contenido,
        string tipo = "application/xml", string? nombre = null)
    {
        var cuerpo = new ByteArrayContent(contenido);
        cuerpo.Headers.ContentType = new MediaTypeHeaderValue(tipo);
        var msg = new HttpRequestMessage(HttpMethod.Post, "/entrada/facturas") { Content = cuerpo };
        if (nombre is not null) msg.Headers.Add("X-Archivo", nombre);
        return c.SendAsync(msg);
    }

    private static Task<HttpResponseMessage> EnviarMultipartAsync(HttpClient c, byte[] contenido, string nombre)
    {
        var form = new MultipartFormDataContent();
        var archivo = new ByteArrayContent(contenido);
        archivo.Headers.ContentType = new MediaTypeHeaderValue("application/xml");
        form.Add(archivo, "factura", nombre);
        return c.PostAsync("/entrada/facturas", form);
    }

    private static Task<HttpResponseMessage> EnviarJsonAsync(HttpClient c, byte[] contenido, string nombre) =>
        c.PostAsJsonAsync("/entrada/facturas", new { archivo = nombre, contenidoBase64 = Convert.ToBase64String(contenido) });

    private static async Task<Entrega> LeerAsync(HttpResponseMessage r, HttpStatusCode esperado)
    {
        Assert.Equal(esperado, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Entrega>())!;
    }

    private async Task<byte[]> ContenidoGuardadoAsync(long entregaId)
    {
        await using var conn = await api.ConexionAsync();
        await using var cmd = new Npgsql.NpgsqlCommand("select contenido from entrega where id = @i", conn);
        cmd.Parameters.AddWithValue("i", entregaId);
        return (byte[])(await cmd.ExecuteScalarAsync())!;
    }

    private async Task<long> ContarEntregasAsync(HttpClient admin)
    {
        var org = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/auth/yo")).GetProperty("organizacion").GetProperty("id").GetInt64();
        await using var conn = await api.ConexionAsync();
        await using var cmd = new Npgsql.NpgsqlCommand("select count(*) from entrega where organizacion_id = @o", conn);
        cmd.Parameters.AddWithValue("o", org);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private static Task<HttpResponseMessage> EnviarAsync(HttpClient c, string formato, byte[] contenido, string nombre) =>
        formato switch
        {
            "crudo" => EnviarCrudoAsync(c, contenido, nombre: nombre),
            "multipart" => EnviarMultipartAsync(c, contenido, nombre),
            _ => EnviarJsonAsync(c, contenido, nombre),
        };

    [Theory]
    [InlineData("crudo")]
    [InlineData("multipart")]
    [InlineData("json")]
    public async Task CadaFormatoCreaUnaEntregaRecibidaConSusDocumentos(string formato)
    {
        var (_, herramienta) = await ConectarAsync();
        var xml = Muestra("factura-electricidad.xml");

        var entrega = await LeerAsync(await EnviarAsync(herramienta, formato, xml, "factura-1001.xml"), HttpStatusCode.Created);

        Assert.Equal("recibida", entrega.Estado);
        Assert.False(entrega.Repetida);
        Assert.Equal("factura-1001.xml", entrega.Archivo);
        var doc = Assert.Single(entrega.Documentos);
        Assert.Equal(new Documento(0, "76111111-6/33/1001", 33, 1001, "pendiente"), doc);
        Assert.Empty(entrega.Errores);

        var consultada = await herramienta.GetFromJsonAsync<Entrega>($"/entrada/facturas/{entrega.EntregaId}");
        Assert.Equal(entrega.EntregaId, consultada!.EntregaId);
        Assert.Equal(entrega.Documentos, consultada.Documentos);
        Assert.Equal(entrega.RecibidaEn, consultada.RecibidaEn);

        // Byte a byte igual al enviado (ISO-8859-1 intacto).
        Assert.Equal(xml, await ContenidoGuardadoAsync(entrega.EntregaId));
    }

    [Fact]
    public async Task ElMismoArchivoPorCualquierFormatoEsLaMismaEntrega()
    {
        var (admin, herramienta) = await ConectarAsync();
        var xml = Muestra("factura-electricidad.xml");

        var primera = await LeerAsync(await EnviarCrudoAsync(herramienta, xml), HttpStatusCode.Created);
        var segunda = await LeerAsync(await EnviarMultipartAsync(herramienta, xml, "otro-nombre.xml"), HttpStatusCode.Created);
        var tercera = await LeerAsync(await EnviarJsonAsync(herramienta, xml, "x.xml"), HttpStatusCode.Created);

        Assert.True(segunda.Repetida);
        Assert.True(tercera.Repetida);
        foreach (var e in new[] { segunda, tercera })
        {
            Assert.Equal(primera.EntregaId, e.EntregaId);
            Assert.Equal(primera.Archivo, e.Archivo);
            Assert.Equal(primera.RecibidaEn, e.RecibidaEn);
            Assert.Equal(primera.Documentos, e.Documentos);
        }
        Assert.Equal(1, await ContarEntregasAsync(admin));
    }

    [Fact]
    public async Task UnArchivoCambiadoEsUnaEntregaNueva()
    {
        var (admin, herramienta) = await ConectarAsync();
        var xml = Muestra("factura-electricidad.xml");
        var cambiado = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(xml).Replace("<QtyItem>", "<QtyItem>1"));

        var a = await LeerAsync(await EnviarCrudoAsync(herramienta, xml), HttpStatusCode.Created);
        var b = await LeerAsync(await EnviarCrudoAsync(herramienta, cambiado), HttpStatusCode.Created);

        Assert.NotEqual(a.EntregaId, b.EntregaId);
        Assert.False(b.Repetida);
        Assert.Equal(2, await ContarEntregasAsync(admin));
    }

    [Fact]
    public async Task ElMismoArchivoEnOtraOrganizacionNoEsRepetido()
    {
        var (_, uno) = await ConectarAsync();
        var (_, otro) = await ConectarAsync();
        var xml = Muestra("factura-electricidad.xml");

        var a = await LeerAsync(await EnviarCrudoAsync(uno, xml), HttpStatusCode.Created);
        var b = await LeerAsync(await EnviarCrudoAsync(otro, xml), HttpStatusCode.Created);

        Assert.NotEqual(a.EntregaId, b.EntregaId);
        Assert.False(b.Repetida);
        // Ninguna ve la entrega de la otra.
        Assert.Equal(HttpStatusCode.NotFound, (await uno.GetAsync($"/entrada/facturas/{b.EntregaId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.GetAsync($"/entrada/facturas/{a.EntregaId}")).StatusCode);
    }

    [Fact]
    public async Task UnEnvioConUnDteMaloGuardaLosDemasYReportaElError()
    {
        var (_, herramienta) = await ConectarAsync();

        var entrega = await LeerAsync(await EnviarCrudoAsync(herramienta, Muestra("envio-3-dte.xml")), HttpStatusCode.Created);

        Assert.Equal("recibida", entrega.Estado);
        Assert.Equal([0, 2], entrega.Documentos.Select(d => d.Indice));
        Assert.Equal([3001L, 3003L], entrega.Documentos.Select(d => d.Folio));
        var error = Assert.Single(entrega.Errores);
        Assert.Equal(new Error("campo_faltante", "Falta el campo «Folio».", 1, "Folio"), error);

        var consultada = await herramienta.GetFromJsonAsync<Entrega>($"/entrada/facturas/{entrega.EntregaId}");
        Assert.Equal(entrega.Errores, consultada!.Errores);
    }

    [Fact]
    public async Task UnPdfSeGuardaSinLeer()
    {
        var (_, herramienta) = await ConectarAsync();
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n% factura de prueba\n%%EOF\n");

        var entrega = await LeerAsync(await EnviarCrudoAsync(herramienta, pdf, "application/pdf", "f.pdf"), HttpStatusCode.Created);

        Assert.Equal("sin_leer", entrega.Estado);
        Assert.Empty(entrega.Documentos);
        Assert.Empty(entrega.Errores);
        Assert.Equal(pdf, await ContenidoGuardadoAsync(entrega.EntregaId));
    }

    [Theory]
    [InlineData("no-es-dte.xml", "no_es_dte")]
    [InlineData("xxe.xml", "xml_no_permitido")]
    [InlineData("billion-laughs.xml", "xml_no_permitido")]
    public async Task LoQueNoEsUnaFacturaQuedaRechazadoYRegistrado(string muestra, string codigo)
    {
        var (admin, herramienta) = await ConectarAsync();
        var contenido = Muestra(muestra);

        var entrega = await LeerAsync(await EnviarCrudoAsync(herramienta, contenido), HttpStatusCode.UnprocessableEntity);
        Assert.Equal("rechazada", entrega.Estado);
        Assert.Equal(codigo, Assert.Single(entrega.Errores).Codigo);
        Assert.Equal(contenido, await ContenidoGuardadoAsync(entrega.EntregaId));

        // El reintento ve la misma respuesta, con el mismo código.
        var repetida = await LeerAsync(await EnviarCrudoAsync(herramienta, contenido), HttpStatusCode.UnprocessableEntity);
        Assert.True(repetida.Repetida);
        Assert.Equal(entrega.EntregaId, repetida.EntregaId);
        Assert.Equal(1, await ContarEntregasAsync(admin));
    }

    [Fact]
    public async Task LosErroresDeLaPeticionNoGuardanNada()
    {
        var (admin, herramienta) = await ConectarAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await EnviarCrudoAsync(herramienta, [])).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await EnviarCrudoAsync(herramienta, "hola"u8.ToArray(), "text/plain")).StatusCode);
        var grande = new byte[RecepcionLimite + 1];
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await EnviarCrudoAsync(herramienta, grande)).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await EnviarJsonAsync(herramienta, grande, "g.xml")).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await EnviarMultipartAsync(herramienta, grande, "g.xml")).StatusCode);

        var malJson = new StringContent("{\"archivo\":\"a.xml\",\"contenidoBase64\":\"no es base64!\"}", Encoding.UTF8, "application/json");
        var r = await herramienta.PostAsync("/entrada/facturas", malJson);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("formato_invalido", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());

        var sinArchivo = new MultipartFormDataContent { { new StringContent("x"), "campo" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await herramienta.PostAsync("/entrada/facturas", sinArchivo)).StatusCode);

        Assert.Equal(0, await ContarEntregasAsync(admin));
    }

    private const int RecepcionLimite = 2_000_000;

    [Fact]
    public async Task ElArchivoDeExactamenteDosMegasSeAcepta()
    {
        var (_, herramienta) = await ConectarAsync();
        var justo = new byte[RecepcionLimite];
        Array.Fill(justo, (byte)'a');
        // No es una factura, pero pasa el límite de tamaño y se registra como rechazada.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await EnviarCrudoAsync(herramienta, justo)).StatusCode);
    }

    [Fact]
    public async Task SinLlaveOConCookieNoSePuedeEnviar()
    {
        var (admin, herramienta) = await ConectarAsync();
        var xml = Muestra("factura-electricidad.xml");

        var anonimo = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await EnviarCrudoAsync(anonimo, xml)).StatusCode);
        // La sesión del administrador (cookie + cabecera CSRF) no sirve en /entrada.
        Assert.Equal(HttpStatusCode.Unauthorized, (await EnviarCrudoAsync(admin, xml)).StatusCode);

        // Llave revocada.
        var conexiones = await admin.GetFromJsonAsync<JsonElement>("/api/v1/conexiones");
        var id = conexiones[0].GetProperty("id").GetInt64();
        (await admin.PostAsync($"/api/v1/conexiones/{id}/revocar", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await EnviarCrudoAsync(herramienta, xml)).StatusCode);
        Assert.Equal(0, await ContarEntregasAsync(admin));
    }

    [Fact]
    public async Task EnviosSimultaneosDelMismoArchivoDejanUnaEntrega()
    {
        var (admin, herramienta) = await ConectarAsync();
        var xml = Muestra("envio-3-dte.xml");

        var respuestas = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => EnviarCrudoAsync(herramienta, xml)));
        var entregas = await Task.WhenAll(respuestas.Select(r => LeerAsync(r, HttpStatusCode.Created)));

        Assert.Single(entregas.Select(e => e.EntregaId).Distinct());
        Assert.Single(entregas, e => !e.Repetida);
        Assert.Equal(1, await ContarEntregasAsync(admin));
    }

    [Fact]
    public async Task ElNombreDelArchivoSeLimpia()
    {
        var (_, herramienta) = await ConectarAsync();
        var r = await EnviarCrudoAsync(herramienta, Muestra("factura-exenta.xml"), nombre: "C:\\facturas\\2026\\f-1.xml");
        Assert.Equal("f-1.xml", (await LeerAsync(r, HttpStatusCode.Created)).Archivo);

        var sinNombre = await EnviarCrudoAsync(herramienta, Muestra("factura-combustible-sin-namespace.xml"));
        Assert.Equal("sin-nombre", (await LeerAsync(sinNombre, HttpStatusCode.Created)).Archivo);
    }
}
