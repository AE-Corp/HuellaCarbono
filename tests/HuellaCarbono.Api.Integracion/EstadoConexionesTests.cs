using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HuellaCarbono.Api.Integracion;

// SPEC-estado-conexiones.md: POST /entrada/inventario y GET /api/v1/conexiones/{id}/estado.
[Collection(ColeccionApi.Nombre)]
public class EstadoConexionesTests(ApiConBaseDePrueba api)
{
    private sealed record Diferencia(string Clave, string Estado, long? EntregaId);
    private sealed record Sincronizacion(DateTime InformadoEn, bool Vigente, string Estado, int EnFuente, int AlDia,
        int Faltan, int Desactualizadas, int Rechazadas, int SoloEnHuella, List<Diferencia> Diferencias, bool DiferenciasTruncadas);
    private sealed record Totales(long Total, long Recibidas, long SinLeer, long Rechazadas, long Documentos);
    private sealed record EntregaResumida(long Id, string Archivo, string Estado, DateTime RecibidaEn, long Documentos);
    private sealed record Estado(long Id, string Nombre, bool Activa, string Prefijo, DateTime? UltimoUso, string EstadoConexion,
        Totales Entregas, List<EntregaResumida> UltimasEntregas, Sincronizacion? Sincronizacion);

    private const string Electricidad = "76111111-6/33/1001";
    private const string Combustible = "76333333-7/33/2002";
    private const string NotaCredito = "76111111-6/61/55";

    private static byte[] Muestra(string nombre) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Muestras", "dte", nombre));

    private static string Hash(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    private async Task<(HttpClient Admin, HttpClient Herramienta, long Id)> ConectarAsync()
    {
        var admin = await api.CuentaNuevaAsync();
        var r = await admin.PostAsJsonAsync("/api/v1/conexiones", new { nombre = "ERP " + Guid.NewGuid().ToString("N")[..6] });
        var creada = await r.Content.ReadFromJsonAsync<JsonElement>();
        var herramienta = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        herramienta.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", creada.GetProperty("llave").GetString());
        return (admin, herramienta, creada.GetProperty("id").GetInt64());
    }

    private static async Task EnviarAsync(HttpClient herramienta, byte[] xml)
    {
        var cuerpo = new ByteArrayContent(xml);
        cuerpo.Headers.ContentType = new MediaTypeHeaderValue("application/xml");
        var r = await herramienta.PostAsync("/entrada/facturas", cuerpo);
        Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.UnprocessableEntity, r.StatusCode.ToString());
    }

    private static async Task<Sincronizacion> InformarAsync(HttpClient herramienta, params object[] documentos)
    {
        var r = await herramienta.PostAsJsonAsync("/entrada/inventario", new { documentos });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Sincronizacion>())!;
    }

    private static async Task<Estado> EstadoAsync(HttpClient admin, long id) =>
        (await admin.GetFromJsonAsync<Estado>($"/api/v1/conexiones/{id}/estado"))!;

    [Fact]
    public async Task ConexionNuevaNuncaUsadaYSinInventario()
    {
        var (admin, _, id) = await ConectarAsync();

        var estado = await EstadoAsync(admin, id);

        Assert.Equal("nunca", estado.EstadoConexion);
        Assert.Null(estado.Sincronizacion);
        Assert.Equal(0, estado.Entregas.Total);
        Assert.Empty(estado.UltimasEntregas);

        var lista = await admin.GetFromJsonAsync<JsonElement>("/api/v1/conexiones");
        Assert.Equal("nunca", lista[0].GetProperty("estadoConexion").GetString());
        Assert.Equal(JsonValueKind.Null, lista[0].GetProperty("sincronizacion").ValueKind);
    }

    [Fact]
    public async Task TodoEnviadoEsSincronizadaYLaConexionQuedaConectada()
    {
        var (admin, herramienta, id) = await ConectarAsync();
        var luz = Muestra("factura-electricidad.xml");
        var diesel = Muestra("factura-combustible-sin-namespace.xml");
        await EnviarAsync(herramienta, luz);
        await EnviarAsync(herramienta, diesel);

        var s = await InformarAsync(herramienta,
            new { clave = Electricidad, hash = Hash(luz) },
            new { clave = "76.333.333-7/33/2002", hash = Hash(diesel).ToUpperInvariant() });   // se normalizan

        Assert.Equal("sincronizada", s.Estado);
        Assert.True(s.Vigente);
        Assert.Equal((2, 2, 0, 0, 0, 0), (s.EnFuente, s.AlDia, s.Faltan, s.Desactualizadas, s.Rechazadas, s.SoloEnHuella));
        Assert.Empty(s.Diferencias);

        var estado = await EstadoAsync(admin, id);
        Assert.Equal("conectada", estado.EstadoConexion);
        Assert.Equal(new Totales(2, 2, 0, 0, 2), estado.Entregas);
        Assert.Equal(2, estado.UltimasEntregas.Count);
        Assert.Equal("sincronizada", estado.Sincronizacion!.Estado);

        var lista = await admin.GetFromJsonAsync<JsonElement>("/api/v1/conexiones");
        var resumen = lista[0].GetProperty("sincronizacion");
        Assert.Equal("sincronizada", resumen.GetProperty("estado").GetString());
        Assert.Equal(0, resumen.GetProperty("diferencias").GetInt32());
    }

    [Fact]
    public async Task DetectaFaltantesCambiadasRechazadasYSoloEnHuella()
    {
        var (admin, herramienta, id) = await ConectarAsync();
        var luz = Muestra("factura-electricidad.xml");
        var diesel = Muestra("factura-combustible-sin-namespace.xml");
        var malo = Muestra("no-es-dte.xml");
        await EnviarAsync(herramienta, luz);
        await EnviarAsync(herramienta, diesel);
        await EnviarAsync(herramienta, malo);
        // La fuente cambió la factura de electricidad después de enviarla.
        var luzCambiada = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(luz).Replace("<QtyItem>", "<QtyItem>1"));

        var s = await InformarAsync(herramienta,
            new { clave = Electricidad, hash = Hash(luzCambiada) },         // desactualizada
            new { clave = NotaCredito, hash = Hash(Muestra("nota-credito.xml")) },   // falta
            new { clave = "76444444-2/33/3001", hash = Hash(malo) });       // rechazada
        // Combustible se envió pero la fuente ya no lo informa: solo en Huella.

        Assert.Equal("con_diferencias", s.Estado);
        Assert.Equal((3, 0, 1, 1, 1, 1), (s.EnFuente, s.AlDia, s.Faltan, s.Desactualizadas, s.Rechazadas, s.SoloEnHuella));
        Assert.Equal(["falta", "desactualizada", "rechazada", "solo_en_huella"], s.Diferencias.Select(d => d.Estado));
        Assert.Equal([NotaCredito, Electricidad, "76444444-2/33/3001", Combustible], s.Diferencias.Select(d => d.Clave));
        Assert.Null(s.Diferencias[0].EntregaId);
        Assert.All(s.Diferencias.Skip(1), d => Assert.NotNull(d.EntregaId));

        // Al reenviar la factura cambiada y la que faltaba, queda al día (lo rechazado sigue pendiente de corregir).
        await EnviarAsync(herramienta, luzCambiada);
        await EnviarAsync(herramienta, Muestra("nota-credito.xml"));
        var estado = await EstadoAsync(admin, id);
        var despues = estado.Sincronizacion!;
        Assert.Equal((2, 0, 0, 1), (despues.AlDia, despues.Faltan, despues.Desactualizadas, despues.Rechazadas));
        Assert.Equal(new Totales(5, 4, 0, 1, 4), estado.Entregas);
    }

    [Fact]
    public async Task SinHashSoloComparaPorClaveYCadaInformeReemplazaAlAnterior()
    {
        var (_, herramienta, _) = await ConectarAsync();
        await EnviarAsync(herramienta, Muestra("factura-electricidad.xml"));

        var primero = await InformarAsync(herramienta, new { clave = Electricidad }, new { clave = NotaCredito });
        Assert.Equal((2, 1, 1), (primero.EnFuente, primero.AlDia, primero.Faltan));

        var segundo = await InformarAsync(herramienta, new { clave = Electricidad });
        Assert.Equal(("sincronizada", 1, 1, 0), (segundo.Estado, segundo.EnFuente, segundo.AlDia, segundo.Faltan));

        var vacio = await InformarAsync(herramienta);
        Assert.Equal((0, 1), (vacio.EnFuente, vacio.SoloEnHuella));
        Assert.Equal("sincronizada", vacio.Estado);
    }

    [Fact]
    public async Task LasEntregasDeOtraOrganizacionNoCuentan()
    {
        var (_, otra, _) = await ConectarAsync();
        var luz = Muestra("factura-electricidad.xml");
        await EnviarAsync(otra, luz);

        var (_, herramienta, _) = await ConectarAsync();
        var s = await InformarAsync(herramienta, new { clave = Electricidad, hash = Hash(luz) });

        Assert.Equal((0, 1), (s.AlDia, s.Faltan));
    }

    [Theory]
    [InlineData("""{ }""")]
    [InlineData("""{ "documentos": [ { "clave": "76111111-6/33" } ] }""")]
    [InlineData("""{ "documentos": [ { "clave": "76111111-5/33/1001" } ] }""")]
    [InlineData("""{ "documentos": [ { "clave": "76111111-6/33/1001", "hash": "abc" } ] }""")]
    [InlineData("""{ "documentos": [ { "clave": "76111111-6/33/1001" }, { "clave": "76.111.111-6/33/1001" } ] }""")]
    [InlineData("""no es json""")]
    public async Task InventarioInvalidoEs400(string cuerpo)
    {
        var (_, herramienta, _) = await ConectarAsync();

        var r = await herramienta.PostAsync("/entrada/inventario", new StringContent(cuerpo, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("inventario_invalido", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());
    }

    [Fact]
    public async Task ElInventarioExigeLlaveYElEstadoEsSoloDelAdminDeLaOrganizacion()
    {
        var (admin, _, id) = await ConectarAsync();

        // Una cookie de sesión no sirve en /entrada.
        var conCookie = await admin.PostAsJsonAsync("/entrada/inventario", new { documentos = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Unauthorized, conCookie.StatusCode);

        var analista = await api.UsuarioAsync(admin, "analista");
        Assert.Equal(HttpStatusCode.Forbidden, (await analista.GetAsync($"/api/v1/conexiones/{id}/estado")).StatusCode);

        var otroAdmin = await api.CuentaNuevaAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await otroAdmin.GetAsync($"/api/v1/conexiones/{id}/estado")).StatusCode);
    }

    [Fact]
    public async Task RevocadaSeMuestraComoRevocada()
    {
        var (admin, herramienta, id) = await ConectarAsync();
        await InformarAsync(herramienta);
        (await admin.PostAsync($"/api/v1/conexiones/{id}/revocar", null)).EnsureSuccessStatusCode();

        var estado = await EstadoAsync(admin, id);

        Assert.Equal("revocada", estado.EstadoConexion);
        Assert.NotNull(estado.Sincronizacion);   // el último inventario se conserva
    }
}
