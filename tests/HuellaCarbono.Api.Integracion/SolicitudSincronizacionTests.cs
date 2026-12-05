using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HuellaCarbono.Api.Integracion;

// SPEC-estado-conexiones.md: botón «Sincronizar» (solicitud) y su ciclo pendiente → en curso → completada.
[Collection(ColeccionApi.Nombre)]
public class SolicitudSincronizacionTests(ApiConBaseDePrueba api)
{
    private sealed record Solicitud(long Id, string Estado, DateTime SolicitadaEn, string SolicitadaPor,
        DateTime? TomadaEn, DateTime? TerminadaEn, string? Mensaje);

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

    private static async Task<Solicitud> SolicitarAsync(HttpClient admin, long id, HttpStatusCode esperado)
    {
        var r = await admin.PostAsync($"/api/v1/conexiones/{id}/sincronizar", null);
        Assert.Equal(esperado, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Solicitud>())!;
    }

    private static async Task<Solicitud?> UltimaAsync(HttpClient admin, long id)
    {
        var e = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/conexiones/{id}/estado");
        var s = e.GetProperty("ultimaSolicitud");
        return s.ValueKind == JsonValueKind.Null ? null : s.Deserialize<Solicitud>(JsonSerializerOptions.Web);
    }

    [Fact]
    public async Task CicloCompletoDeUnaSolicitud()
    {
        var (admin, herramienta, id) = await ConectarAsync();
        Assert.Null(await UltimaAsync(admin, id));

        // Sin solicitud, la herramienta no tiene nada que hacer.
        Assert.Equal(HttpStatusCode.NoContent, (await herramienta.PostAsync("/entrada/solicitud/tomar", null)).StatusCode);

        var creada = await SolicitarAsync(admin, id, HttpStatusCode.Created);
        Assert.Equal("pendiente", creada.Estado);
        Assert.Equal("Admin de prueba", creada.SolicitadaPor);

        // Apretar de nuevo devuelve la misma solicitud abierta.
        var otraVez = await SolicitarAsync(admin, id, HttpStatusCode.OK);
        Assert.Equal(creada.Id, otraVez.Id);

        var tomarR = await herramienta.PostAsync("/entrada/solicitud/tomar", null);
        Assert.Equal(HttpStatusCode.OK, tomarR.StatusCode);
        var tomada = (await tomarR.Content.ReadFromJsonAsync<Solicitud>())!;
        Assert.Equal((creada.Id, "en_curso"), (tomada.Id, tomada.Estado));
        Assert.NotNull(tomada.TomadaEn);
        Assert.Equal("en_curso", (await UltimaAsync(admin, id))!.Estado);

        // Ya tomada: otra consulta no la vuelve a entregar.
        Assert.Equal(HttpStatusCode.NoContent, (await herramienta.PostAsync("/entrada/solicitud/tomar", null)).StatusCode);

        var fin = await herramienta.PostAsJsonAsync($"/entrada/solicitud/{tomada.Id}/terminar",
            new { estado = "completada", mensaje = "5 enviadas, 0 con error." });
        Assert.Equal(HttpStatusCode.OK, fin.StatusCode);

        var ultima = (await UltimaAsync(admin, id))!;
        Assert.Equal(("completada", "5 enviadas, 0 con error."), (ultima.Estado, ultima.Mensaje));
        Assert.NotNull(ultima.TerminadaEn);

        // Terminada: no se puede terminar de nuevo, y se puede pedir otra.
        var repetir = await herramienta.PostAsJsonAsync($"/entrada/solicitud/{tomada.Id}/terminar", new { estado = "fallida" });
        Assert.Equal(HttpStatusCode.Conflict, repetir.StatusCode);
        var nueva = await SolicitarAsync(admin, id, HttpStatusCode.Created);
        Assert.NotEqual(creada.Id, nueva.Id);

        // Queda en el historial.
        var historial = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/auditoria?entidad=conexion&id={id}");
        Assert.Contains(historial.GetProperty("elementos").EnumerateArray(), e => e.GetProperty("accion").GetString() == "sincronizar");
    }

    [Fact]
    public async Task UnaSolicitudTomadaSinRespuestaVenceYNoBloqueaLaSiguiente()
    {
        var (admin, herramienta, id) = await ConectarAsync();
        var s = await SolicitarAsync(admin, id, HttpStatusCode.Created);
        (await herramienta.PostAsync("/entrada/solicitud/tomar", null)).EnsureSuccessStatusCode();

        await using (var conn = await api.ConexionAsync())
        await using (var cmd = new Npgsql.NpgsqlCommand(
            "update solicitud_sincronizacion set tomada_en = now() - interval '11 minutes' where id = @i", conn))
        {
            cmd.Parameters.AddWithValue("i", s.Id);
            await cmd.ExecuteNonQueryAsync();
        }

        var vencida = (await UltimaAsync(admin, id))!;
        Assert.Equal("vencida", vencida.Estado);
        Assert.Contains("10 minutos", vencida.Mensaje);
        Assert.NotEqual(s.Id, (await SolicitarAsync(admin, id, HttpStatusCode.Created)).Id);
    }

    [Fact]
    public async Task ValidacionesYPermisos()
    {
        var (admin, herramienta, id) = await ConectarAsync();
        var s = await SolicitarAsync(admin, id, HttpStatusCode.Created);

        // Terminar una pendiente (no tomada) → 409; estado inválido → 400.
        Assert.Equal(HttpStatusCode.Conflict,
            (await herramienta.PostAsJsonAsync($"/entrada/solicitud/{s.Id}/terminar", new { estado = "completada" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await herramienta.PostAsJsonAsync($"/entrada/solicitud/{s.Id}/terminar", new { estado = "lista" })).StatusCode);

        // Otra conexión (aunque sea de la misma organización) no ve ni termina solicitudes ajenas.
        var (_, otra, _) = await ConectarAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await otra.PostAsync("/entrada/solicitud/tomar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await otra.PostAsJsonAsync($"/entrada/solicitud/{s.Id}/terminar", new { estado = "completada" })).StatusCode);

        // Solo el admin de la organización; con la llave no se puede pedir; revocada → 409.
        var analista = await api.UsuarioAsync(admin, "analista");
        Assert.Equal(HttpStatusCode.Forbidden, (await analista.PostAsync($"/api/v1/conexiones/{id}/sincronizar", null)).StatusCode);
        var otroAdmin = await api.CuentaNuevaAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await otroAdmin.PostAsync($"/api/v1/conexiones/{id}/sincronizar", null)).StatusCode);
        // (con la cabecera anti-CSRF, para que la respuesta dependa solo de la autenticación)
        var conLlave = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/conexiones/{id}/sincronizar");
        conLlave.Headers.Add("X-Requested-With", "huella-web");
        Assert.Equal(HttpStatusCode.Unauthorized, (await herramienta.SendAsync(conLlave)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.PostAsync("/entrada/solicitud/tomar", null)).StatusCode);

        (await admin.PostAsync($"/api/v1/conexiones/{id}/revocar", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/v1/conexiones/{id}/sincronizar", null)).StatusCode);
    }
}
