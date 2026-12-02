using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HuellaCarbono.Api.Integracion;

[Collection(ColeccionApi.Nombre)]
public class OrganizacionTests(ApiConBaseDePrueba api)
{
    // PNG de 1×1 píxel.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

    private static async Task<JsonElement> OrganizacionAsync(HttpClient c) =>
        (await c.GetFromJsonAsync<JsonElement>("/api/v1/auth/yo")).GetProperty("organizacion");

    private static Task<HttpResponseMessage> SubirAsync(HttpClient c, byte[] archivo) =>
        c.PutAsJsonAsync("/api/v1/organizacion/logo", new { contenidoBase64 = Convert.ToBase64String(archivo) });

    private static async Task<string?> CodigoAsync(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString();

    [Fact]
    public async Task SeSubeSeMuestraYSeQuitaElLogo()
    {
        var admin = await api.CuentaNuevaAsync();
        Assert.Equal(JsonValueKind.Null, (await OrganizacionAsync(admin)).GetProperty("logo").ValueKind);

        Assert.Equal(HttpStatusCode.NoContent, (await SubirAsync(admin, Png)).StatusCode);

        var url = (await OrganizacionAsync(admin)).GetProperty("logo").GetString()!;
        var logo = await admin.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, logo.StatusCode);
        Assert.Equal("image/png", logo.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png, await logo.Content.ReadAsByteArrayAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/api/v1/organizacion/logo")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await OrganizacionAsync(admin)).GetProperty("logo").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/v1/organizacion/logo")).StatusCode);
    }

    [Fact]
    public async Task UnLogoNuevoCambiaLaUrl()
    {
        var admin = await api.CuentaNuevaAsync();
        (await SubirAsync(admin, Png)).EnsureSuccessStatusCode();
        var primera = (await OrganizacionAsync(admin)).GetProperty("logo").GetString();

        (await SubirAsync(admin, Png)).EnsureSuccessStatusCode();

        Assert.NotEqual(primera, (await OrganizacionAsync(admin)).GetProperty("logo").GetString());
    }

    [Fact]
    public async Task RechazaArchivosQueNoSonImagen()
    {
        var admin = await api.CuentaNuevaAsync();
        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"u8.ToArray();

        var r = await SubirAsync(admin, svg);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("logo_formato", await CodigoAsync(r));
    }

    [Fact]
    public async Task RechazaImagenesDeMasDe512Kb()
    {
        var admin = await api.CuentaNuevaAsync();
        var grande = new byte[512 * 1024 + 1];
        Png.CopyTo(grande, 0);

        var r = await SubirAsync(admin, grande);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("logo_grande", await CodigoAsync(r));
    }

    [Fact]
    public async Task SoloElAdministradorCambiaLaOrganizacion()
    {
        var admin = await api.CuentaNuevaAsync();
        var analista = await api.UsuarioAsync(admin, "analista");

        Assert.Equal(HttpStatusCode.Forbidden, (await SubirAsync(analista, Png)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await analista.PutAsJsonAsync("/api/v1/organizacion", new { nombre = "Otro nombre" })).StatusCode);

        // Pero sí ve el logo de su organización.
        (await SubirAsync(admin, Png)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await analista.GetAsync("/api/v1/organizacion/logo")).StatusCode);
    }

    [Fact]
    public async Task OtraOrganizacionNoVeElLogo()
    {
        var duena = await api.CuentaNuevaAsync();
        var otra = await api.CuentaNuevaAsync();
        (await SubirAsync(duena, Png)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, (await otra.GetAsync("/api/v1/organizacion/logo")).StatusCode);
    }

    [Fact]
    public async Task SeEditaElNombreYQuedaEnElHistorial()
    {
        var admin = await api.CuentaNuevaAsync();

        var r = await admin.PutAsJsonAsync("/api/v1/organizacion", new { nombre = "  Nombre nuevo  " });

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal("Nombre nuevo", (await OrganizacionAsync(admin)).GetProperty("nombre").GetString());
        var historial = await admin.GetFromJsonAsync<JsonElement>("/api/v1/auditoria?entidad=organizacion");
        Assert.Contains("Nombre nuevo", historial.GetRawText());
    }

    [Fact]
    public async Task RechazaUnNombreVacio()
    {
        var admin = await api.CuentaNuevaAsync();

        var r = await admin.PutAsJsonAsync("/api/v1/organizacion", new { nombre = " " });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
