using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HuellaCarbono.Api.Facturas;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HuellaCarbono.Api.Integracion;

// Procesamiento automático (MAPA-facturas-automaticas.md): lo recibido se convierte en registros con las reglas.
[Collection(ColeccionApi.Nombre)]
public class ProcesamientoFacturasTests(ApiConBaseDePrueba api)
{
    private const int Electricidad = 2;
    private const string Documento = "33-1001 76111111-6";
    private sealed record Periodo(long Id, int Anio);
    private sealed record RegistroLeido(long Id, string? ReferenciaDoc, decimal Cantidad, string Unidad, string Estado, decimal? KgCo2e);

    private static byte[] Muestra(string nombre) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Muestras", "dte", nombre));

    private static byte[] Cambiar(byte[] xml, string de, string a) =>
        Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(xml).Replace(de, a));

    private ServicioProcesamiento Procesador => api.Services.GetRequiredService<ServicioProcesamiento>();
    private Task ProcesarAsync() => Procesador.ProcesarPendientesAsync(CancellationToken.None);

    // Cuenta nueva (una instalación, período del año en curso) con una conexión de envío y, si se pide, la regla
    // de electricidad.
    private async Task<(HttpClient Admin, HttpClient Herramienta, long ConexionId, long PeriodoId)> PrepararAsync(bool conRegla = true)
    {
        var admin = await api.CuentaNuevaAsync();
        if (conRegla)
            (await admin.PostAsJsonAsync("/api/v1/reglas/proveedores",
                new { rutEmisor = "76111111-6", itemContiene = "energia activa", categoriaId = Electricidad })).EnsureSuccessStatusCode();
        var r = await admin.PostAsJsonAsync("/api/v1/conexiones", new { nombre = "ERP " + Guid.NewGuid().ToString("N")[..6] });
        var creada = await r.Content.ReadFromJsonAsync<JsonElement>();
        var herramienta = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        herramienta.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", creada.GetProperty("llave").GetString());
        var periodo = (await admin.GetFromJsonAsync<List<Periodo>>("/api/v1/periodos"))!.Single(p => p.Anio == 2026);
        return (admin, herramienta, creada.GetProperty("id").GetInt64(), periodo.Id);
    }

    private static async Task EnviarAsync(HttpClient herramienta, byte[] xml)
    {
        var cuerpo = new ByteArrayContent(xml);
        cuerpo.Headers.ContentType = new MediaTypeHeaderValue("application/xml");
        Assert.Equal(HttpStatusCode.Created, (await herramienta.PostAsync("/entrada/facturas", cuerpo)).StatusCode);
    }

    private static async Task<List<RegistroLeido>> RegistrosAsync(HttpClient admin, long periodo) =>
        (await admin.GetFromJsonAsync<List<RegistroLeido>>($"/api/v1/registros?periodo={periodo}"))!;

    private static async Task<JsonElement> FacturasAsync(HttpClient admin, long conexion) =>
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/conexiones/{conexion}/estado")).GetProperty("facturas");

    private async Task SqlAsync(string sql, params (string, object)[] parametros)
    {
        await using var conn = await api.ConexionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (n, v) in parametros) cmd.Parameters.AddWithValue(n, v);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string PrimerMotivo(JsonElement facturas) =>
        facturas.GetProperty("problemas")[0].GetProperty("motivos")[0].GetProperty("codigo").GetString()!;

    [Fact]
    public async Task UnaFacturaRecibidaSeConvierteEnUnRegistroCalculadoConEvidencia()
    {
        var (admin, herramienta, conexion, periodo) = await PrepararAsync();
        await EnviarAsync(herramienta, Muestra("factura-electricidad.xml"));

        await ProcesarAsync();

        var registro = Assert.Single(await RegistrosAsync(admin, periodo));
        Assert.Equal((Documento, 1234.5m, "kwh", "borrador"), (registro.ReferenciaDoc, registro.Cantidad, registro.Unidad, registro.Estado));
        Assert.True(registro.KgCo2e > 0);

        var totales = (await FacturasAsync(admin, conexion)).GetProperty("totales");
        Assert.Equal(1, totales.GetProperty("procesadas").GetInt64());
        Assert.Equal(1, totales.GetProperty("registros").GetInt64());

        // El historial muestra la conexión como autora y la factura queda como evidencia del registro.
        var historial = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/auditoria?entidad=registro_actividad&id={registro.Id}");
        var crear = historial.GetProperty("elementos").EnumerateArray().Single(e => e.GetProperty("accion").GetString() == "crear");
        Assert.StartsWith("ERP ", crear.GetProperty("usuario").GetProperty("nombre").GetString());
        var evidencias = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/registros/{registro.Id}/evidencias");
        Assert.Equal(1, evidencias.GetArrayLength());

        // Procesar de nuevo no duplica nada.
        await ProcesarAsync();
        Assert.Single(await RegistrosAsync(admin, periodo));
    }

    [Fact]
    public async Task SinReglaQuedaPorAsignarYSeProcesaAlCrearLaRegla()
    {
        var (admin, herramienta, conexion, periodo) = await PrepararAsync(conRegla: false);
        await EnviarAsync(herramienta, Muestra("factura-electricidad.xml"));
        await ProcesarAsync();

        var facturas = await FacturasAsync(admin, conexion);
        Assert.Equal(1, facturas.GetProperty("totales").GetProperty("porAsignar").GetInt64());
        Assert.Equal("sin_regla_proveedor", PrimerMotivo(facturas));
        Assert.Empty(await RegistrosAsync(admin, periodo));

        // Crear la regla vuelve a poner la factura en la cola.
        (await admin.PostAsJsonAsync("/api/v1/reglas/proveedores",
            new { rutEmisor = "76111111-6", itemContiene = "energia activa", categoriaId = Electricidad })).EnsureSuccessStatusCode();
        await ProcesarAsync();
        Assert.Single(await RegistrosAsync(admin, periodo));
        Assert.Equal(1, (await FacturasAsync(admin, conexion)).GetProperty("totales").GetProperty("procesadas").GetInt64());
    }

    [Fact]
    public async Task UnaFacturaModificadaActualizaSuRegistro()
    {
        var (admin, herramienta, conexion, periodo) = await PrepararAsync();
        var original = Muestra("factura-electricidad.xml");
        await EnviarAsync(herramienta, original);
        await ProcesarAsync();
        var antes = Assert.Single(await RegistrosAsync(admin, periodo));
        await SqlAsync("update registro_actividad set estado = 'revisado' where id = @id", ("id", antes.Id));

        await EnviarAsync(herramienta, Cambiar(original, "<QtyItem>1234.5</QtyItem>", "<QtyItem>1500</QtyItem>"));
        await ProcesarAsync();

        var despues = Assert.Single(await RegistrosAsync(admin, periodo));
        Assert.Equal(antes.Id, despues.Id);
        Assert.Equal((1500m, "borrador"), (despues.Cantidad, despues.Estado));   // un cambio lo devuelve a borrador
        Assert.True(despues.KgCo2e > antes.KgCo2e);
        var historial = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/auditoria?entidad=registro_actividad&id={antes.Id}");
        Assert.Contains(historial.GetProperty("elementos").EnumerateArray(), e => e.GetProperty("accion").GetString() == "editar");
        Assert.Equal(2, (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/registros/{antes.Id}/evidencias")).GetArrayLength());
        Assert.Equal(2, (await FacturasAsync(admin, conexion)).GetProperty("totales").GetProperty("procesadas").GetInt64());
    }

    [Fact]
    public async Task NoPisaUnRegistroAprobadoNiUnaFacturaRegistradaAMano()
    {
        var (admin, herramienta, conexion, periodo) = await PrepararAsync();
        var original = Muestra("factura-electricidad.xml");
        await EnviarAsync(herramienta, original);
        await ProcesarAsync();
        var registro = Assert.Single(await RegistrosAsync(admin, periodo));
        await SqlAsync("update registro_actividad set estado = 'aprobado' where id = @id", ("id", registro.Id));

        await EnviarAsync(herramienta, Cambiar(original, "<QtyItem>1234.5</QtyItem>", "<QtyItem>1500</QtyItem>"));
        await ProcesarAsync();
        Assert.Equal("registro_aprobado", PrimerMotivo(await FacturasAsync(admin, conexion)));
        Assert.Equal(1234.5m, Assert.Single(await RegistrosAsync(admin, periodo)).Cantidad);

        // Otra organización registró a mano la misma factura: la automática no la pisa.
        var (admin2, herramienta2, conexion2, periodo2) = await PrepararAsync();
        var instalacion = (await admin2.GetFromJsonAsync<JsonElement>("/api/v1/instalaciones"))[0].GetProperty("id").GetInt64();
        (await admin2.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = instalacion, periodoId = periodo2, categoriaId = Electricidad, fechaInicio = "2026-01-01",
            fechaFin = "2026-01-31", cantidad = 10, unidad = "kwh", referenciaDoc = Documento,
        })).EnsureSuccessStatusCode();
        await EnviarAsync(herramienta2, original);
        await ProcesarAsync();
        Assert.Equal("documento_duplicado", PrimerMotivo(await FacturasAsync(admin2, conexion2)));
        Assert.Equal(10m, Assert.Single(await RegistrosAsync(admin2, periodo2)).Cantidad);
    }

    [Fact]
    public async Task SinPeriodoOPeriodoCerradoSeResuelveYSeReintenta()
    {
        var (admin, herramienta, conexion, periodo) = await PrepararAsync();

        // Consumo de 2027: la cuenta nueva solo tiene el período 2026.
        await EnviarAsync(herramienta, Cambiar(Muestra("factura-electricidad.xml"), "2026-01-", "2027-01-"));
        await ProcesarAsync();
        Assert.Equal("sin_periodo", PrimerMotivo(await FacturasAsync(admin, conexion)));
        (await admin.PostAsJsonAsync("/api/v1/periodos", new { anio = 2027 })).EnsureSuccessStatusCode();
        await ProcesarAsync();
        var p2027 = (await admin.GetFromJsonAsync<List<Periodo>>("/api/v1/periodos"))!.Single(p => p.Anio == 2027);
        Assert.Single(await RegistrosAsync(admin, p2027.Id));

        // Período 2026 cerrado: rechazada; al reabrirlo y reprocesar, se registra.
        await SqlAsync("update periodo_reporte set bloqueado = true where id = @id", ("id", periodo));
        await EnviarAsync(herramienta, Muestra("factura-electricidad.xml"));
        await ProcesarAsync();
        Assert.Equal("periodo_cerrado", PrimerMotivo(await FacturasAsync(admin, conexion)));
        await SqlAsync("update periodo_reporte set bloqueado = false where id = @id", ("id", periodo));
        var reprocesar = await admin.PostAsync("/api/v1/conexiones/reprocesar-facturas", null);
        Assert.Equal(1, (await reprocesar.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reintentados").GetInt32());
        await ProcesarAsync();
        Assert.Single(await RegistrosAsync(admin, periodo));
    }

    [Fact]
    public async Task NotasDeCreditoQuedanPorAsignarYLasVersionesViejasSeDescartan()
    {
        var (admin, herramienta, conexion, periodo) = await PrepararAsync();
        await EnviarAsync(herramienta, Muestra("nota-credito.xml"));

        // Dos versiones de la misma factura llegan antes de procesar: solo se aplica la última.
        var original = Muestra("factura-electricidad.xml");
        await EnviarAsync(herramienta, original);
        await EnviarAsync(herramienta, Cambiar(original, "<QtyItem>1234.5</QtyItem>", "<QtyItem>1500</QtyItem>"));
        await ProcesarAsync();

        var facturas = await FacturasAsync(admin, conexion);
        Assert.Equal("nota_credito", PrimerMotivo(facturas));
        Assert.Contains("1001", facturas.GetProperty("problemas")[0].GetProperty("motivos")[0].GetProperty("mensaje").GetString());
        Assert.Equal(1500m, Assert.Single(await RegistrosAsync(admin, periodo)).Cantidad);
        await using var conn = await api.ConexionAsync();
        await using var cmd = new NpgsqlCommand(
            "select count(*) from entrega_documento d join entrega e on e.id = d.entrega_id where e.conexion_id = @c and d.estado = 'reemplazado'", conn);
        cmd.Parameters.AddWithValue("c", conexion);
        Assert.Equal(1L, await cmd.ExecuteScalarAsync());
    }
}
