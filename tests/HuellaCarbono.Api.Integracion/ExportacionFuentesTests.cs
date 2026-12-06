using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;

namespace HuellaCarbono.Api.Integracion;

// La exportación lleva el factor y la fuente de cada registro, y la fecha de cierre del período.
[Collection(ColeccionApi.Nombre)]
public class ExportacionFuentesTests(ApiConBaseDePrueba api)
{
    private sealed record Item(long Id, int Anio);

    private static int AnioActual => DateTime.UtcNow.Year;

    private static async Task<long> PeriodoCalculadoAsync(HttpClient c)
    {
        var periodo = (await c.GetFromJsonAsync<List<Item>>("/api/v1/periodos"))!.Single(p => p.Anio == AnioActual);
        var instalacion = (await c.GetFromJsonAsync<List<Item>>("/api/v1/instalaciones"))![0];
        (await c.PostAsJsonAsync("/api/v1/registros", new
        {
            instalacionId = instalacion.Id, periodoId = periodo.Id, categoriaId = 2,
            fechaInicio = $"{AnioActual}-02-01", fechaFin = $"{AnioActual}-02-28",
            cantidad = 1000m, unidad = "kWh", referenciaDoc = "FAC-T6",
        })).EnsureSuccessStatusCode();
        (await c.PostAsync($"/api/v1/periodos/{periodo.Id}/calcular", null)).EnsureSuccessStatusCode();
        return periodo.Id;
    }

    private static async Task<XLWorkbook> ExcelAsync(HttpClient c, long periodo) =>
        new(new MemoryStream(await c.GetByteArrayAsync($"/api/v1/periodos/{periodo}/exportar?formato=xlsx")));

    [Fact]
    public async Task ElExcelTraeElFactorYLaFuenteDelCalculo()
    {
        var admin = await api.CuentaNuevaAsync("CL");
        var periodo = await PeriodoCalculadoAsync(admin);
        var registro = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/registros?periodo={periodo}"))[0].GetProperty("id").GetInt64();
        var traza = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/registros/{registro}/trazabilidad");

        using var libro = await ExcelAsync(admin, periodo);
        var hoja = libro.Worksheet("Registros");
        var fuentes = libro.Worksheet("Fuentes");

        Assert.Equal(traza.GetProperty("factor").GetProperty("kgCo2e").GetDecimal(), (decimal)hoja.Cell(2, 12).GetDouble());
        Assert.Equal("kWh", hoja.Cell(2, 13).GetString());
        var nombre = traza.GetProperty("fuente").GetProperty("nombre").GetString()!;
        Assert.StartsWith($"[1] {nombre}", hoja.Cell(2, 14).GetString());
        Assert.Equal(nombre, fuentes.Cell(2, 2).GetString());
        Assert.Equal(traza.GetProperty("fuente").GetProperty("url").GetString(), fuentes.Cell(2, 6).GetString());
    }

    [Fact]
    public async Task ElExcelCuentaLasEvidenciasDeCadaRegistro()
    {
        var admin = await api.CuentaNuevaAsync();
        var periodo = await PeriodoCalculadoAsync(admin);
        var registro = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/registros?periodo={periodo}"))[0].GetProperty("id").GetInt64();
        foreach (var texto in new[] { "uno", "dos" })
            (await admin.PostAsJsonAsync($"/api/v1/registros/{registro}/evidencias", new
            {
                nombre = $"{texto}.pdf",
                contenidoBase64 = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes($"%PDF-1.7\n{texto}\n%%EOF")),
            })).EnsureSuccessStatusCode();

        using var libro = await ExcelAsync(admin, periodo);
        Assert.Equal(2d, libro.Worksheet("Registros").Cell(2, 15).GetDouble());
        Assert.Contains("1 de 1 registro tiene documentos de respaldo adjuntos (2 archivos).",
            libro.Worksheet("Resumen").CellsUsed().Select(c => c.GetString()));

        var pdf = await admin.GetByteArrayAsync($"/api/v1/periodos/{periodo}/exportar?formato=pdf");
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
    }

    [Fact]
    public async Task UnPeriodoCerradoIndicaLaFechaDeCierre()
    {
        var admin = await api.CuentaNuevaAsync();
        var periodo = await PeriodoCalculadoAsync(admin);
        (await admin.PostAsJsonAsync($"/api/v1/periodos/{periodo}/cerrar", new { aceptarAdvertencias = true })).EnsureSuccessStatusCode();

        using var libro = await ExcelAsync(admin, periodo);

        var hoy = DateTime.UtcNow.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains(libro.Worksheet("Resumen").CellsUsed(), c => c.GetString().Contains($"cerrado el {hoy}"));
        var pdf = await admin.GetByteArrayAsync($"/api/v1/periodos/{periodo}/exportar?formato=pdf");
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
    }
}
