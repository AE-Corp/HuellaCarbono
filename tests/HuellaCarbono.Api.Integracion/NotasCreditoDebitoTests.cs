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

// Las notas de crédito y débito se aplican solas a la factura que corrigen (CodRef 1 anula, 2 corrige texto,
// 3 corrige montos).
[Collection(ColeccionApi.Nombre)]
public class NotasCreditoDebitoTests(ApiConBaseDePrueba api)
{
    private const int Electricidad = 2;
    private const string Rut = "76111111-6";
    private sealed record Periodo(long Id, int Anio);
    private sealed record RegistroLeido(long Id, string? ReferenciaDoc, decimal Cantidad, string Estado, decimal? KgCo2e);

    private static byte[] Muestra(string nombre) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Muestras", "dte", nombre));

    private static byte[] Cambiar(byte[] xml, params (string De, string A)[] cambios)
    {
        var texto = Encoding.Latin1.GetString(xml);
        foreach (var (de, a) in cambios)
        {
            Assert.Contains(de, texto);
            texto = texto.Replace(de, a);
        }
        return Encoding.Latin1.GetBytes(texto);
    }

    private static readonly byte[] Factura = Muestra("factura-electricidad.xml");   // folio 1001, 1234,5 kWh

    // Nota basada en la muestra (crédito 55, CodRef 3, 34,5 kWh, corrige la factura 1001).
    private static byte[] Nota(int tipo = 61, int folio = 55, int codRef = 3, string cantidad = "34.5",
        int tipoRef = 33, int folioRef = 1001) =>
        Cambiar(Muestra("nota-credito.xml"),
            ("<TipoDTE>61</TipoDTE>", $"<TipoDTE>{tipo}</TipoDTE>"),
            ("<Folio>55</Folio>", $"<Folio>{folio}</Folio>"),
            ("<CodRef>3</CodRef>", $"<CodRef>{codRef}</CodRef>"),
            ("<QtyItem>34.5</QtyItem>", $"<QtyItem>{cantidad}</QtyItem>"),
            ("<TpoDocRef>33</TpoDocRef><FolioRef>1001</FolioRef>", $"<TpoDocRef>{tipoRef}</TpoDocRef><FolioRef>{folioRef}</FolioRef>"),
            ("<RE>76111111-6</RE><TD>61</TD><F>55</F>", $"<RE>76111111-6</RE><TD>{tipo}</TD><F>{folio}</F>"));

    private Task ProcesarAsync() =>
        api.Services.GetRequiredService<ServicioProcesamiento>().ProcesarPendientesAsync(CancellationToken.None);

    private async Task<(HttpClient Admin, HttpClient Herramienta, long PeriodoId)> PrepararAsync()
    {
        var admin = await api.CuentaNuevaAsync();
        (await admin.PostAsJsonAsync("/api/v1/reglas/proveedores",
            new { rutEmisor = Rut, itemContiene = "energia activa", categoriaId = Electricidad })).EnsureSuccessStatusCode();
        var r = await admin.PostAsJsonAsync("/api/v1/conexiones", new { nombre = "ERP " + Guid.NewGuid().ToString("N")[..6] });
        var creada = await r.Content.ReadFromJsonAsync<JsonElement>();
        var herramienta = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        herramienta.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", creada.GetProperty("llave").GetString());
        var periodo = (await admin.GetFromJsonAsync<List<Periodo>>("/api/v1/periodos"))!.Single(p => p.Anio == 2026);
        return (admin, herramienta, periodo.Id);
    }

    private static async Task EnviarAsync(HttpClient herramienta, byte[] xml)
    {
        var cuerpo = new ByteArrayContent(xml);
        cuerpo.Headers.ContentType = new MediaTypeHeaderValue("application/xml");
        Assert.Equal(HttpStatusCode.Created, (await herramienta.PostAsync("/entrada/facturas", cuerpo)).StatusCode);
    }

    private static async Task<List<RegistroLeido>> RegistrosAsync(HttpClient admin, long periodo) =>
        (await admin.GetFromJsonAsync<List<RegistroLeido>>($"/api/v1/registros?periodo={periodo}"))!;

    // Estado y resultado (o primer motivo) de la última versión de un documento recibido.
    private static async Task<(string Estado, string Texto, string? Codigo)> DocumentoAsync(HttpClient admin, string clave)
    {
        var lista = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/entregas?buscar={Uri.EscapeDataString(clave)}");
        var d = lista.GetProperty("entregas").EnumerateArray()
            .SelectMany(e => e.GetProperty("documentos").EnumerateArray())
            .First(x => x.GetProperty("clave").GetString() == clave);
        var motivos = d.GetProperty("motivos");
        return (d.GetProperty("estado").GetString()!,
            motivos.GetArrayLength() > 0 ? motivos[0].GetProperty("mensaje").GetString()! : d.GetProperty("resultado").GetString() ?? "",
            motivos.GetArrayLength() > 0 ? motivos[0].GetProperty("codigo").GetString() : null);
    }

    private async Task SqlAsync(string sql, params (string, object)[] parametros)
    {
        await using var conn = await api.ConexionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (n, v) in parametros) cmd.Parameters.AddWithValue(n, v);
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task UnaNotaDeCreditoRestaSuCantidadAlRegistroDeLaFactura()
    {
        var (admin, herramienta, periodo) = await PrepararAsync();
        await EnviarAsync(herramienta, Factura);
        await ProcesarAsync();
        var antes = Assert.Single(await RegistrosAsync(admin, periodo));
        await SqlAsync("update registro_actividad set estado = 'revisado' where id = @id", ("id", antes.Id));

        await EnviarAsync(herramienta, Nota());
        await ProcesarAsync();

        var despues = Assert.Single(await RegistrosAsync(admin, periodo));
        Assert.Equal((antes.Id, 1200m, "borrador"), (despues.Id, despues.Cantidad, despues.Estado));
        Assert.True(despues.KgCo2e < antes.KgCo2e);   // se recalcula
        var (estado, texto, _) = await DocumentoAsync(admin, $"{Rut}/61/55");
        Assert.Equal("procesado", estado);
        Assert.Contains("Resta 34,5 kwh a la factura N.º 1001", texto);

        // La nota queda como evidencia y el cambio en el historial.
        Assert.Equal(2, (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/registros/{antes.Id}/evidencias")).GetArrayLength());
        var historial = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/auditoria?entidad=registro_actividad&id={antes.Id}");
        Assert.Contains(historial.GetProperty("elementos").EnumerateArray(), e => e.GetProperty("accion").GetString() == "editar");

        // Procesar de nuevo no la aplica dos veces.
        await SqlAsync("update entrega_documento set estado = 'pendiente' where clave = @c", ("c", $"{Rut}/61/55"));
        await ProcesarAsync();
        Assert.Equal(1200m, Assert.Single(await RegistrosAsync(admin, periodo)).Cantidad);
    }

    [Fact]
    public async Task UnaNotaQueLlegaAntesQueLaFacturaSeAplicaCuandoLlega()
    {
        var (admin, herramienta, periodo) = await PrepararAsync();
        await EnviarAsync(herramienta, Nota());
        await ProcesarAsync();
        var (estado, _, codigo) = await DocumentoAsync(admin, $"{Rut}/61/55");
        Assert.Equal(("por_asignar", "factura_no_recibida"), (estado, codigo));

        await EnviarAsync(herramienta, Factura);
        await ProcesarAsync();

        Assert.Equal(1200m, Assert.Single(await RegistrosAsync(admin, periodo)).Cantidad);
        Assert.Equal("procesado", (await DocumentoAsync(admin, $"{Rut}/61/55")).Estado);
        Assert.Contains("1 nota aplicada", (await DocumentoAsync(admin, $"{Rut}/33/1001")).Texto);
    }

    [Fact]
    public async Task UnaNotaDeDebitoSumaYUnaQueSoloCorrigeTextoNoCambiaNada()
    {
        var (admin, herramienta, periodo) = await PrepararAsync();
        await EnviarAsync(herramienta, Factura);
        await EnviarAsync(herramienta, Nota(tipo: 56, folio: 7, cantidad: "100"));
        await EnviarAsync(herramienta, Nota(folio: 56, codRef: 2, cantidad: "999"));
        await ProcesarAsync();

        Assert.Equal(1334.5m, Assert.Single(await RegistrosAsync(admin, periodo)).Cantidad);
        Assert.Contains("Suma 100 kwh", (await DocumentoAsync(admin, $"{Rut}/56/7")).Texto);
        var texto = await DocumentoAsync(admin, $"{Rut}/61/56");
        Assert.Equal("procesado", texto.Estado);
        Assert.Contains("Solo corrige texto", texto.Texto);
    }

    [Fact]
    public async Task UnaNotaDeCreditoQueAnulaEliminaLosRegistrosYUnaDeDebitoPuedeAnularla()
    {
        var (admin, herramienta, periodo) = await PrepararAsync();
        await EnviarAsync(herramienta, Factura);
        await ProcesarAsync();
        Assert.Single(await RegistrosAsync(admin, periodo));

        await EnviarAsync(herramienta, Nota(codRef: 1, cantidad: "1234.5"));
        await ProcesarAsync();
        Assert.Empty(await RegistrosAsync(admin, periodo));
        Assert.Contains("Anula la factura N.º 1001", (await DocumentoAsync(admin, $"{Rut}/61/55")).Texto);

        // Una nota de débito que anula la nota de crédito: la factura vuelve a contar.
        await EnviarAsync(herramienta, Nota(tipo: 56, folio: 8, codRef: 1, tipoRef: 61, folioRef: 55));
        await ProcesarAsync();
        Assert.Equal(1234.5m, Assert.Single(await RegistrosAsync(admin, periodo)).Cantidad);
        Assert.Contains("Anula la nota de crédito N.º 55", (await DocumentoAsync(admin, $"{Rut}/56/8")).Texto);
    }

    [Fact]
    public async Task UnaNotaQueDejariaElConsumoNegativoQuedaPorAsignarSinTocarLaFactura()
    {
        var (admin, herramienta, periodo) = await PrepararAsync();
        await EnviarAsync(herramienta, Factura);
        await EnviarAsync(herramienta, Nota(cantidad: "5000"));
        await ProcesarAsync();

        Assert.Equal(1234.5m, Assert.Single(await RegistrosAsync(admin, periodo)).Cantidad);
        var (estado, _, codigo) = await DocumentoAsync(admin, $"{Rut}/61/55");
        Assert.Equal(("por_asignar", "ajuste_negativo"), (estado, codigo));
    }

    [Fact]
    public async Task UnaNotaSobreUnRegistroAprobadoQuedaRechazada()
    {
        var (admin, herramienta, periodo) = await PrepararAsync();
        await EnviarAsync(herramienta, Factura);
        await ProcesarAsync();
        var registro = Assert.Single(await RegistrosAsync(admin, periodo));
        await SqlAsync("update registro_actividad set estado = 'aprobado' where id = @id", ("id", registro.Id));

        await EnviarAsync(herramienta, Nota());
        await ProcesarAsync();

        Assert.Equal(1234.5m, Assert.Single(await RegistrosAsync(admin, periodo)).Cantidad);
        var (estado, texto, codigo) = await DocumentoAsync(admin, $"{Rut}/61/55");
        Assert.Equal(("rechazado", "registro_aprobado"), (estado, codigo));
        Assert.StartsWith("La nota de crédito N.º 55 corrige la factura N.º 1001", texto);
    }

    [Fact]
    public async Task UnaNuevaVersionDeLaFacturaMantieneLasNotasAplicadas()
    {
        var (admin, herramienta, periodo) = await PrepararAsync();
        await EnviarAsync(herramienta, Factura);
        await EnviarAsync(herramienta, Nota());
        await ProcesarAsync();
        Assert.Equal(1200m, Assert.Single(await RegistrosAsync(admin, periodo)).Cantidad);

        await EnviarAsync(herramienta, Cambiar(Factura, ("<QtyItem>1234.5</QtyItem>", "<QtyItem>1500</QtyItem>")));
        await ProcesarAsync();
        Assert.Equal(1465.5m, Assert.Single(await RegistrosAsync(admin, periodo)).Cantidad);
    }
}
