using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;

namespace HuellaCarbono.Api.Integracion;

[Collection(ColeccionApi.Nombre)]
public class ImportacionTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio, string? Nombre);
    private sealed record RegistroLeido(long Id, string? ReferenciaDoc, decimal Cantidad, string Unidad, decimal? KgCo2e);

    private static int Anio => DateTime.UtcNow.Year;

    private static async Task<(long Periodo, string Instalacion)> DatosAsync(HttpClient c)
    {
        var periodo = (await c.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == Anio);
        var instalacion = (await c.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0];
        return (periodo.Id, instalacion.Nombre!);
    }

    private static string Csv(string instalacion, params string[] documentos) =>
        "instalacion;categoria;fecha_inicio;fecha_fin;cantidad;unidad;documento\n" +
        string.Concat(documentos.Select((d, i) =>
            $"{instalacion};S2_ELEC;01/{i % 12 + 1:00}/{Anio};28/{i % 12 + 1:00}/{Anio};{(i + 1) * 100};kWh;{d}\n"));

    private static Task<HttpResponseMessage> ImportarAsync(HttpClient c, long periodo, string contenido, bool confirmar,
        string archivo = "registros.csv") =>
        c.PostAsJsonAsync($"/api/v1/periodos/{periodo}/importar", new { archivo, contenido, confirmar });

    private static async Task<List<RegistroLeido>> RegistrosAsync(HttpClient c, long periodo) =>
        (await c.GetFromJsonAsync<List<RegistroLeido>>($"/api/v1/registros?periodo={periodo}"))!;

    [Fact]
    public async Task ValidarNoGuardaNada()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);

        var r = await ImportarAsync(admin, periodo, Csv(instalacion, "F-1", "F-2", "F-3"), confirmar: false);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var cuerpo = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, cuerpo.GetProperty("filas").GetInt32());
        Assert.Equal(3, cuerpo.GetProperty("validas").GetInt32());
        Assert.Equal(0, cuerpo.GetProperty("errores").GetArrayLength());
        Assert.Empty(await RegistrosAsync(admin, periodo));
    }

    [Fact]
    public async Task ImportarCreaTodosLosRegistrosYSePuedenCalcular()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);

        var r = await ImportarAsync(admin, periodo, Csv(instalacion, "F-1", "F-2"), confirmar: true);

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal(2, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("creados").GetInt32());
        var registros = await RegistrosAsync(admin, periodo);
        Assert.Equal(["F-1", "F-2"], registros.Select(x => x.ReferenciaDoc).Order());
        Assert.All(registros, x => Assert.Equal("kwh", x.Unidad));

        (await admin.PostAsync($"/api/v1/periodos/{periodo}/calcular", null)).EnsureSuccessStatusCode();
        Assert.All(await RegistrosAsync(admin, periodo), x => Assert.NotNull(x.KgCo2e));
    }

    [Fact]
    public async Task ConUnaFilaConErrorNoSeImportaNinguna()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        var csv = Csv(instalacion, "F-1") + $"No existe;S2_ELEC;01/05/{Anio};31/05/{Anio};10;kWh;F-2\n";

        var r = await ImportarAsync(admin, periodo, csv, confirmar: true);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var error = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errores")[0];
        Assert.Equal(3, error.GetProperty("fila").GetInt32());
        Assert.Equal("instalacion", error.GetProperty("columna").GetString());
        Assert.Empty(await RegistrosAsync(admin, periodo));
    }

    [Fact]
    public async Task FacturaYaRegistradaEsErrorDeSuFila()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        (await ImportarAsync(admin, periodo, Csv(instalacion, "F-7"), confirmar: true, "primero.csv")).EnsureSuccessStatusCode();

        var r = await ImportarAsync(admin, periodo, Csv(instalacion, "F-8", "f-7"), confirmar: false, "segundo.csv");

        var error = Assert.Single((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errores").EnumerateArray());
        Assert.Equal(3, error.GetProperty("fila").GetInt32());
        Assert.Equal("documento", error.GetProperty("columna").GetString());
        Assert.Contains("ya está registrada", error.GetProperty("mensaje").GetString());
    }

    [Fact]
    public async Task ElMismoArchivoNoSeImportaDosVeces()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        var csv = Csv(instalacion, "");
        (await ImportarAsync(admin, periodo, csv, confirmar: true)).EnsureSuccessStatusCode();

        var r = await ImportarAsync(admin, periodo, csv, confirmar: true);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("archivo_ya_importado", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());
        Assert.Single(await RegistrosAsync(admin, periodo));
    }

    [Fact]
    public async Task SiSeEliminaronSusRegistrosElArchivoSePuedeVolverAImportar()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        var csv = Csv(instalacion, "F-30");
        (await ImportarAsync(admin, periodo, csv, confirmar: true)).EnsureSuccessStatusCode();
        var id = (await RegistrosAsync(admin, periodo)).Single().Id;
        (await admin.DeleteAsync($"/api/v1/registros/{id}")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Created, (await ImportarAsync(admin, periodo, csv, confirmar: true)).StatusCode);
    }

    [Fact]
    public async Task NoSeImportaEnUnPeriodoCerrado()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        (await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/cerrar", new { aceptarAdvertencias = true })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Conflict, (await ImportarAsync(admin, periodo, Csv(instalacion, "F-1"), confirmar: true)).StatusCode);
    }

    [Theory]
    [InlineData("revisor", HttpStatusCode.Forbidden)]
    [InlineData("auditor", HttpStatusCode.Forbidden)]
    [InlineData("analista", HttpStatusCode.Created)]
    public async Task ImportanAdminYAnalista(string rol, HttpStatusCode esperado)
    {
        var admin = await api.CuentaNuevaAsync();
        var usuario = await api.UsuarioAsync(admin, rol);
        var (periodo, instalacion) = await DatosAsync(admin);

        Assert.Equal(esperado, (await ImportarAsync(usuario, periodo, Csv(instalacion, "F-1"), confirmar: true)).StatusCode);
    }

    [Fact]
    public async Task OtraOrganizacionNoPuedeImportarEnElPeriodo()
    {
        var duena = await api.CuentaNuevaAsync();
        var otra = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(duena);

        Assert.Equal(HttpStatusCode.NotFound, (await ImportarAsync(otra, periodo, Csv(instalacion, "F-1"), confirmar: false)).StatusCode);
    }

    [Fact]
    public async Task CadaRegistroImportadoQuedaEnElHistorial()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        (await ImportarAsync(admin, periodo, Csv(instalacion, "F-1", "F-2"), confirmar: true)).EnsureSuccessStatusCode();

        var historial = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/auditoria?entidad=registro_actividad"))
            .GetProperty("elementos").EnumerateArray().ToList();

        Assert.Equal(2, historial.Count(e => e.GetProperty("accion").GetString() == "crear"));
        Assert.All(historial, e => Assert.NotEqual(JsonValueKind.Null, e.GetProperty("despues").GetProperty("lote_id").ValueKind));
    }

    // El archivo que genera «Descargar plantilla» (BOM, CRLF, punto y coma) debe validar tal cual.
    [Fact]
    public async Task LaPlantillaDeLaPantallaValidaSinCambios()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);
        var plantilla = "\uFEFFinstalacion;categoria;fecha_inicio;fecha_fin;cantidad;unidad;documento\r\n" +
            $"{instalacion};S2_ELEC;01/01/{Anio};31/01/{Anio};12500,5;kwh;FAC-0001\r\n" +
            $"{instalacion};S1_COMB_MOVIL;01/01/{Anio};31/01/{Anio};850;l;\r\n";

        var informe = await (await ImportarAsync(admin, periodo, plantilla, confirmar: false)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(0, informe.GetProperty("errores").GetArrayLength());
        Assert.Equal(2, informe.GetProperty("validas").GetInt32());
    }

    // --- Excel ---

    private static Task<HttpResponseMessage> ImportarExcelAsync(HttpClient c, long periodo, byte[] xlsx, bool confirmar) =>
        c.PostAsJsonAsync($"/api/v1/periodos/{periodo}/importar", new
        {
            archivo = "registros.xlsx", formato = "xlsx", contenidoBase64 = Convert.ToBase64String(xlsx), confirmar,
        });

    private static async Task<byte[]> PlantillaAsync(HttpClient c, long periodo)
    {
        var r = await c.GetAsync($"/api/v1/periodos/{periodo}/importar/plantilla");
        r.EnsureSuccessStatusCode();
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", r.Content.Headers.ContentType?.MediaType);
        return await r.Content.ReadAsByteArrayAsync();
    }

    [Fact]
    public async Task LaPlantillaExcelCompletadaSeImporta()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, instalacion) = await DatosAsync(admin);

        using var libro = new XLWorkbook(new MemoryStream(await PlantillaAsync(admin, periodo)));
        var hoja = libro.Worksheet("Registros");
        // Lista desplegable de instalaciones: la plantilla trae las de la organización.
        Assert.Contains(instalacion, libro.Worksheet("Listas").Column(1).CellsUsed().Select(c => c.GetString()));
        hoja.Cell(2, 1).Value = instalacion;
        hoja.Cell(2, 2).Value = "S2_ELEC";
        hoja.Cell(2, 3).Value = new DateTime(Anio, 5, 1);
        hoja.Cell(2, 4).Value = new DateTime(Anio, 5, 31);
        hoja.Cell(2, 5).Value = 1234.5;
        hoja.Cell(2, 6).Value = "kwh";
        hoja.Cell(2, 7).Value = "XL-1";
        using var salida = new MemoryStream();
        libro.SaveAs(salida);

        var r = await ImportarExcelAsync(admin, periodo, salida.ToArray(), confirmar: true);

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var registro = Assert.Single(await RegistrosAsync(admin, periodo));
        Assert.Equal(1234.5m, registro.Cantidad);
        Assert.Equal("XL-1", registro.ReferenciaDoc);
    }

    [Fact]
    public async Task UnaPlantillaExcelVaciaNoTieneFilas()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, _) = await DatosAsync(admin);

        var informe = await (await ImportarExcelAsync(admin, periodo, await PlantillaAsync(admin, periodo), confirmar: false))
            .Content.ReadFromJsonAsync<JsonElement>();

        Assert.Contains("no tiene filas", informe.GetProperty("errores")[0].GetProperty("mensaje").GetString());
    }

    [Fact]
    public async Task UnArchivoQueNoEsExcelDevuelve400()
    {
        var admin = await api.CuentaNuevaAsync();
        var (periodo, _) = await DatosAsync(admin);

        var r = await ImportarExcelAsync(admin, periodo, "esto no es un excel"u8.ToArray(), confirmar: false);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("archivo_invalido", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());
    }

    [Fact]
    public async Task SoloQuienPuedeImportarDescargaLaPlantilla()
    {
        var admin = await api.CuentaNuevaAsync();
        var auditor = await api.UsuarioAsync(admin, "auditor");
        var (periodo, _) = await DatosAsync(admin);

        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.GetAsync($"/api/v1/periodos/{periodo}/importar/plantilla")).StatusCode);
    }
}
