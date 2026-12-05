using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

// Evidencias adjuntas a un registro: adjuntar, listar, descargar y eliminar, con permisos y reglas del período.
[Collection(ColeccionApi.Nombre)]
public class EvidenciasTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio);
    private sealed record RegistroLeido(long Id, int Evidencias);

    private static int AnioActual => DateTime.UtcNow.Year;

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nfactura de prueba\n%%EOF");

    private static async Task<(long Registro, long Periodo)> RegistroAsync(HttpClient c)
    {
        var periodo = (await c.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual);
        var instalacion = (await c.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0];
        var r = await c.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = instalacion.Id, periodoId = periodo.Id, categoriaId = 2,
            fechaInicio = $"{AnioActual}-04-01", fechaFin = $"{AnioActual}-04-30", cantidad = 100m, unidad = "kWh",
        });
        r.EnsureSuccessStatusCode();
        return ((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64(), periodo.Id);
    }

    private static Task<HttpResponseMessage> AdjuntarAsync(HttpClient c, long registro, byte[] contenido, string nombre = "factura.pdf") =>
        c.PostAsJsonAsync($"/api/v1/registros/{registro}/evidencias",
            new { nombre, contenidoBase64 = Convert.ToBase64String(contenido) });

    private static async Task<long> AdjuntadaAsync(HttpClient c, long registro, byte[]? contenido = null)
    {
        var r = await AdjuntarAsync(c, registro, contenido ?? Pdf);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private static async Task<string> CodigoAsync(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString()!;

    [Fact]
    public async Task ElAnalistaAdjuntaUnaFacturaYCualquieraLaDescargaIntacta()
    {
        var admin = await api.CuentaNuevaAsync();
        var analista = await api.UsuarioAsync(admin, "analista");
        var auditor = await api.UsuarioAsync(admin, "auditor");
        var (registro, periodo) = await RegistroAsync(analista);

        var id = await AdjuntadaAsync(analista, registro);

        var lista = await auditor.GetFromJsonAsync<JsonElement>($"/api/v1/registros/{registro}/evidencias");
        var e = lista.EnumerateArray().Single();
        Assert.Equal("factura.pdf", e.GetProperty("nombre").GetString());
        Assert.Equal("application/pdf", e.GetProperty("tipoContenido").GetString());
        Assert.Equal(Pdf.Length, e.GetProperty("tamano").GetInt32());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Pdf)), e.GetProperty("hashSha256").GetString());
        Assert.Equal("Usuario analista", e.GetProperty("subidoPor").GetString());

        var descarga = await auditor.GetAsync($"/api/v1/evidencias/{id}/descargar");
        Assert.Equal(HttpStatusCode.OK, descarga.StatusCode);
        Assert.Equal(Pdf, await descarga.Content.ReadAsByteArrayAsync());
        Assert.Equal("application/pdf", descarga.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", descarga.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("nosniff", descarga.Headers.GetValues("X-Content-Type-Options").Single());

        // La tabla de registros muestra cuántas tiene.
        var registros = await admin.GetFromJsonAsync<List<RegistroLeido>>($"/api/v1/registros?periodo={periodo}");
        Assert.Equal(1, registros!.Single(r => r.Id == registro).Evidencias);

        var historial = await admin.GetFromJsonAsync<JsonElement>("/api/v1/auditoria?entidad=evidencia");
        var crear = historial.GetProperty("elementos").EnumerateArray().Single();
        Assert.Equal("crear", crear.GetProperty("accion").GetString());
        Assert.Equal(registro, crear.GetProperty("despues").GetProperty("registro_id").GetInt64());
    }

    [Fact]
    public async Task ElNombreSeLimpiaYLaExtensionSigueAlContenido()
    {
        var admin = await api.CuentaNuevaAsync();
        var (registro, _) = await RegistroAsync(admin);
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

        var r = await AdjuntarAsync(admin, registro, png, "C:\\fotos\\medidor abril.pdf");

        Assert.Equal("medidor abril.png", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("nombre").GetString());
    }

    [Theory]
    [InlineData("texto plano, no es un respaldo", "tipo_no_permitido")]
    [InlineData("<svg onload=\"alert(1)\"></svg>", "tipo_no_permitido")]
    [InlineData("", "archivo_invalido")]
    public async Task SoloSeAceptanPdfImagenesYXml(string contenido, string codigo)
    {
        var admin = await api.CuentaNuevaAsync();
        var (registro, _) = await RegistroAsync(admin);

        var r = await AdjuntarAsync(admin, registro, Encoding.UTF8.GetBytes(contenido));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(codigo, await CodigoAsync(r));
    }

    [Fact]
    public async Task UnArchivoDemasiadoGrandeOMalCodificadoSeRechaza()
    {
        var admin = await api.CuentaNuevaAsync();
        var (registro, _) = await RegistroAsync(admin);
        var grande = new byte[ReglasEvidencia.TamanoMaximo + 1];
        Pdf.CopyTo(grande, 0);

        var r = await AdjuntarAsync(admin, registro, grande);
        Assert.Equal("archivo_muy_grande", await CodigoAsync(r));

        var malo = await admin.PostAsJsonAsync($"/api/v1/registros/{registro}/evidencias",
            new { nombre = "x.pdf", contenidoBase64 = "esto no es base64!" });
        Assert.Equal("archivo_invalido", await CodigoAsync(malo));
    }

    [Fact]
    public async Task ElMismoArchivoNoSeAdjuntaDosVeces()
    {
        var admin = await api.CuentaNuevaAsync();
        var (registro, _) = await RegistroAsync(admin);
        await AdjuntadaAsync(admin, registro);

        var r = await AdjuntarAsync(admin, registro, Pdf, "otra-copia.pdf");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("evidencia_duplicada", await CodigoAsync(r));
    }

    [Fact]
    public async Task UnRegistroAdmiteHastaVeinteEvidencias()
    {
        var admin = await api.CuentaNuevaAsync();
        var (registro, _) = await RegistroAsync(admin);
        for (var i = 0; i < ReglasEvidencia.MaximoPorRegistro; i++)
            await AdjuntadaAsync(admin, registro, Encoding.ASCII.GetBytes($"%PDF-1.7 n.{i}"));

        var r = await AdjuntarAsync(admin, registro, Encoding.ASCII.GetBytes("%PDF-1.7 una más"));

        Assert.Equal("limite_evidencias", await CodigoAsync(r));
    }

    [Theory]
    [InlineData("revisor")]
    [InlineData("auditor")]
    public async Task ElRevisorYElAuditorNoAdjuntanNiEliminan(string rol)
    {
        var admin = await api.CuentaNuevaAsync();
        var (registro, _) = await RegistroAsync(admin);
        var id = await AdjuntadaAsync(admin, registro);
        var usuario = await api.UsuarioAsync(admin, rol);

        Assert.Equal(HttpStatusCode.Forbidden, (await AdjuntarAsync(usuario, registro, Encoding.ASCII.GetBytes("%PDF-otro"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await usuario.DeleteAsync($"/api/v1/evidencias/{id}")).StatusCode);
    }

    [Fact]
    public async Task OtraOrganizacionNoVeNiTocaLasEvidencias()
    {
        var admin = await api.CuentaNuevaAsync();
        var (registro, _) = await RegistroAsync(admin);
        var id = await AdjuntadaAsync(admin, registro);
        var otra = await api.CuentaNuevaAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await otra.GetAsync($"/api/v1/registros/{registro}/evidencias")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otra.GetAsync($"/api/v1/evidencias/{id}/descargar")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otra.DeleteAsync($"/api/v1/evidencias/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AdjuntarAsync(otra, registro, Encoding.ASCII.GetBytes("%PDF-x"))).StatusCode);
    }

    [Fact]
    public async Task ConElPeriodoCerradoNoSeAdjuntaNiSeElimina()
    {
        var admin = await api.CuentaNuevaAsync();
        var (registro, periodo) = await RegistroAsync(admin);
        var id = await AdjuntadaAsync(admin, registro);
        (await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/cerrar", new { aceptarAdvertencias = true })).EnsureSuccessStatusCode();

        Assert.Equal("periodo_bloqueado", await CodigoAsync(await AdjuntarAsync(admin, registro, Encoding.ASCII.GetBytes("%PDF-2"))));
        Assert.Equal("periodo_bloqueado", await CodigoAsync(await admin.DeleteAsync($"/api/v1/evidencias/{id}")));
        // Se siguen pudiendo descargar.
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/v1/evidencias/{id}/descargar")).StatusCode);
    }

    [Fact]
    public async Task UnRegistroAprobadoAceptaRespaldoPeroNoPierdeElQueTiene()
    {
        var admin = await api.CuentaNuevaAsync();
        var revisor = await api.UsuarioAsync(admin, "revisor");
        var (registro, _) = await RegistroAsync(admin);
        var id = await AdjuntadaAsync(admin, registro);
        (await revisor.PostAsJsonAsync("/api/v1/registros/transicion", new { ids = new[] { registro }, estado = "revisado" })).EnsureSuccessStatusCode();
        (await revisor.PostAsJsonAsync("/api/v1/registros/transicion", new { ids = new[] { registro }, estado = "aprobado" })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Created, (await AdjuntarAsync(admin, registro, Encoding.ASCII.GetBytes("%PDF-anexo"))).StatusCode);
        var eliminar = await admin.DeleteAsync($"/api/v1/evidencias/{id}");
        Assert.Equal(HttpStatusCode.Conflict, eliminar.StatusCode);
        Assert.Equal("registro_no_editable", await CodigoAsync(eliminar));
    }

    [Fact]
    public async Task AlEliminarLaEvidenciaQuedaEnElHistorialYElRegistroSePuedeBorrar()
    {
        var admin = await api.CuentaNuevaAsync();
        var (registro, _) = await RegistroAsync(admin);
        var id = await AdjuntadaAsync(admin, registro);

        // Con evidencia, el registro no se borra.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/v1/registros/{registro}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/evidencias/{id}")).StatusCode);
        Assert.Empty((await admin.GetFromJsonAsync<JsonElement>($"/api/v1/registros/{registro}/evidencias")).EnumerateArray());
        var acciones = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/auditoria?entidad=evidencia"))
            .GetProperty("elementos").EnumerateArray().Select(e => e.GetProperty("accion").GetString());
        Assert.Equal(["eliminar", "crear"], acciones);

        Assert.True((await admin.DeleteAsync($"/api/v1/registros/{registro}")).IsSuccessStatusCode);
    }
}
