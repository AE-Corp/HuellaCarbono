using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HuellaCarbono.Api.Seguridad;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace HuellaCarbono.Api.Integracion;

// SPEC-conexiones.md: conexiones con herramientas externas y autenticación por llave en /entrada.
[Collection(ColeccionApi.Nombre)]
public class ConexionesTests(ApiConBaseDePrueba api)
{
    private sealed record Creada(long Id, string Nombre, string Prefijo, string Llave, string UrlBase);
    private sealed record Conexion(long Id, string Nombre, string Prefijo, bool Activa, DateTime? UltimoUso);

    private static async Task<Creada> CrearAsync(HttpClient admin, string? nombre = null)
    {
        var r = await admin.PostAsJsonAsync("/api/v1/conexiones", new { nombre = nombre ?? "ERP " + Guid.NewGuid().ToString("N")[..6] });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Creada>())!;
    }

    // Cliente de una herramienta: sin cookie, solo con la llave.
    private static HttpClient Herramienta(WebApplicationFactory<Program> fabrica, string? llave)
    {
        var c = fabrica.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        if (llave is not null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", llave);
        return c;
    }

    private Task<HttpResponseMessage> PingAsync(string? llave) => Herramienta(api, llave).GetAsync("/entrada/ping");

    private async Task<string> NombreOrganizacionAsync(HttpClient admin) =>
        (await admin.GetFromJsonAsync<JsonElement>("/api/v1/auth/yo")).GetProperty("organizacion").GetProperty("nombre").GetString()!;

    [Fact]
    public async Task LaLlaveNuevaEntraALaOrganizacionCorrecta()
    {
        var admin = await api.CuentaNuevaAsync();
        var creada = await CrearAsync(admin, "ERP SAP");

        Assert.StartsWith("hc_", creada.Llave);
        Assert.Equal(creada.Llave[..8], creada.Prefijo);
        Assert.EndsWith("/entrada", creada.UrlBase);

        var r = await PingAsync(creada.Llave);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var cuerpo = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(await NombreOrganizacionAsync(admin), cuerpo.GetProperty("organizacion").GetString());
        Assert.Equal("ERP SAP", cuerpo.GetProperty("conexion").GetString());

        var lista = (await admin.GetFromJsonAsync<List<Conexion>>("/api/v1/conexiones"))!;
        Assert.NotNull(Assert.Single(lista).UltimoUso);
    }

    [Fact]
    public async Task LaLlaveNoSeVuelveAMostrarNiQuedaEnElHistorial()
    {
        var admin = await api.CuentaNuevaAsync();
        var creada = await CrearAsync(admin);
        var rotada = await (await admin.PostAsync($"/api/v1/conexiones/{creada.Id}/rotar", null))
            .Content.ReadFromJsonAsync<Creada>();

        var listado = await admin.GetStringAsync("/api/v1/conexiones");
        var historial = await admin.GetStringAsync("/api/v1/auditoria?entidad=conexion");
        foreach (var llave in new[] { creada.Llave, rotada!.Llave })
        {
            Assert.DoesNotContain(llave, listado);
            Assert.DoesNotContain(llave, historial);
            Assert.DoesNotContain(llave[3..], historial);
        }
        Assert.Contains("\"rotar\"", historial);
        Assert.Contains(rotada.Prefijo, historial);

        // En la base solo está el hash.
        await using var conn = await api.ConexionAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(
            "select hash_llave from conexion where id = @id", conn);
        cmd.Parameters.AddWithValue("id", creada.Id);
        Assert.Equal(LlaveConexion.CalcularHash(rotada.Llave), (string)(await cmd.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task RotarInvalidaLaLlaveAnterior()
    {
        var admin = await api.CuentaNuevaAsync();
        var creada = await CrearAsync(admin);
        var r = await admin.PostAsync($"/api/v1/conexiones/{creada.Id}/rotar", null);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var nueva = (await r.Content.ReadFromJsonAsync<Creada>())!;

        Assert.NotEqual(creada.Llave, nueva.Llave);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PingAsync(creada.Llave)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PingAsync(nueva.Llave)).StatusCode);
    }

    [Fact]
    public async Task RevocarEsDefinitivoYDesactivaAlUsuarioTecnico()
    {
        var admin = await api.CuentaNuevaAsync();
        var creada = await CrearAsync(admin);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/v1/conexiones/{creada.Id}/revocar", null)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await PingAsync(creada.Llave)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/v1/conexiones/{creada.Id}/revocar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/v1/conexiones/{creada.Id}/rotar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PutAsJsonAsync($"/api/v1/conexiones/{creada.Id}", new { nombre = "Otro nombre" })).StatusCode);

        var conexion = Assert.Single((await admin.GetFromJsonAsync<List<Conexion>>("/api/v1/conexiones"))!);
        Assert.False(conexion.Activa);

        await using var conn = await api.ConexionAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(
            "select u.activo from conexion c join usuario u on u.id = c.usuario_id where c.id = @id", conn);
        cmd.Parameters.AddWithValue("id", creada.Id);
        Assert.False((bool)(await cmd.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task RenombrarCambiaElNombreQueVeLaHerramienta()
    {
        var admin = await api.CuentaNuevaAsync();
        var creada = await CrearAsync(admin);
        var r = await admin.PutAsJsonAsync($"/api/v1/conexiones/{creada.Id}", new { nombre = "  CRM Ventas  " });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var ping = await (await PingAsync(creada.Llave)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("CRM Ventas", ping.GetProperty("conexion").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hc_corta")]
    [InlineData("hc_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]   // formato correcto, no existe
    public async Task CualquierLlaveInvalidaRecibeElMismo401(string? llave)
    {
        var r = await PingAsync(llave);
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        var cuerpo = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("llave_invalida", cuerpo.GetProperty("codigo").GetString());
    }

    [Fact]
    public async Task SesionYLlaveNoSeMezclan()
    {
        var admin = await api.CuentaNuevaAsync();
        var creada = await CrearAsync(admin);

        // La cookie de sesión del admin no sirve en /entrada.
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/entrada/ping")).StatusCode);

        // La llave no sirve en la API de la aplicación.
        var herramienta = Herramienta(api, creada.Llave);
        Assert.Equal(HttpStatusCode.Unauthorized, (await herramienta.GetAsync("/api/v1/periodos")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await herramienta.GetAsync("/api/v1/conexiones")).StatusCode);
    }

    [Theory]
    [InlineData("analista")]
    [InlineData("revisor")]
    [InlineData("auditor")]
    public async Task SoloElAdministradorGestionaConexiones(string rol)
    {
        var admin = await api.CuentaNuevaAsync();
        var creada = await CrearAsync(admin);
        var otro = await api.UsuarioAsync(admin, rol);

        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetAsync("/api/v1/conexiones")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.PostAsJsonAsync("/api/v1/conexiones", new { nombre = "Mía" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.PostAsync($"/api/v1/conexiones/{creada.Id}/rotar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.PostAsync($"/api/v1/conexiones/{creada.Id}/revocar", null)).StatusCode);
    }

    [Fact]
    public async Task UnaOrganizacionNoVeNiTocaConexionesDeOtra()
    {
        var adminA = await api.CuentaNuevaAsync();
        var adminB = await api.CuentaNuevaAsync();
        var deA = await CrearAsync(adminA);

        Assert.Empty((await adminB.GetFromJsonAsync<List<Conexion>>("/api/v1/conexiones"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.PostAsync($"/api/v1/conexiones/{deA.Id}/rotar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.PostAsync($"/api/v1/conexiones/{deA.Id}/revocar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await adminB.PutAsJsonAsync($"/api/v1/conexiones/{deA.Id}", new { nombre = "Robada" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PingAsync(deA.Llave)).StatusCode);
    }

    [Fact]
    public async Task ValidaNombreDuplicadoYLimiteDeConexiones()
    {
        var admin = await api.CuentaNuevaAsync();
        await CrearAsync(admin, "ERP");

        var vacio = await admin.PostAsJsonAsync("/api/v1/conexiones", new { nombre = " " });
        Assert.Equal(HttpStatusCode.BadRequest, vacio.StatusCode);

        var duplicada = await admin.PostAsJsonAsync("/api/v1/conexiones", new { nombre = "erp" });
        Assert.Equal(HttpStatusCode.Conflict, duplicada.StatusCode);
        Assert.Equal("nombre_duplicado", (await duplicada.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());

        for (var i = 1; i < 10; i++) await CrearAsync(admin, $"Conexión {i}");
        var sobra = await admin.PostAsJsonAsync("/api/v1/conexiones", new { nombre = "La once" });
        Assert.Equal(HttpStatusCode.Conflict, sobra.StatusCode);
        Assert.Equal("limite_conexiones", (await sobra.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());

        // Revocar libera un cupo y el nombre.
        var lista = (await admin.GetFromJsonAsync<List<Conexion>>("/api/v1/conexiones"))!;
        await admin.PostAsync($"/api/v1/conexiones/{lista.Single(c => c.Nombre == "ERP").Id}/revocar", null);
        await CrearAsync(admin, "ERP");
    }

    [Fact]
    public async Task ElUsuarioTecnicoNoApareceEnUsuariosNiPuedeIngresar()
    {
        var admin = await api.CuentaNuevaAsync();
        var creada = await CrearAsync(admin, "Integración contable");

        var usuarios = await admin.GetStringAsync("/api/v1/usuarios");
        Assert.DoesNotContain("Integración contable", usuarios);
        Assert.DoesNotContain("conexiones.invalid", usuarios);

        await using var conn = await api.ConexionAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(
            "select u.id, u.email from conexion c join usuario u on u.id = c.usuario_id where c.id = @id", conn);
        cmd.Parameters.AddWithValue("id", creada.Id);
        long usuarioId;
        string email;
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            await r.ReadAsync();
            usuarioId = r.GetInt64(0);
            email = r.GetString(1);
        }

        // Ni con su llave como contraseña ni editándolo desde «Usuarios».
        var login = await api.Cliente().PostAsJsonAsync("/api/v1/auth/login", new { email, clave = creada.Llave });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        var editar = await admin.PutAsJsonAsync($"/api/v1/usuarios/{usuarioId}", new { nombre = "Persona", rol = "admin", activo = true });
        Assert.Equal(HttpStatusCode.NotFound, editar.StatusCode);
    }

    [Fact]
    public async Task LimiteDePeticionesPorConexion()
    {
        await using var fabrica = api.WithWebHostBuilder(b => b.UseSetting("Entrada:PeticionesPorMinuto", "3"));
        var admin = fabrica.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        admin.DefaultRequestHeaders.Add("X-Requested-With", "huella-web");
        (await admin.PostAsJsonAsync("/api/v1/auth/registro", new
        {
            organizacion = "Org límite",
            pais = "CL",
            nombre = "Admin",
            email = $"limite-{Guid.NewGuid():N}@prueba.test",
            clave = ApiConBaseDePrueba.Clave,
        })).EnsureSuccessStatusCode();
        var primera = await CrearAsync(admin);
        var segunda = await CrearAsync(admin);

        var herramienta = Herramienta(fabrica, primera.Llave);
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await herramienta.GetAsync("/entrada/ping")).StatusCode);
        var frenada = await herramienta.GetAsync("/entrada/ping");
        Assert.Equal(HttpStatusCode.TooManyRequests, frenada.StatusCode);
        Assert.NotNull(frenada.Headers.RetryAfter);

        // El límite es por conexión: otra conexión de la misma organización sigue funcionando.
        Assert.Equal(HttpStatusCode.OK, (await Herramienta(fabrica, segunda.Llave).GetAsync("/entrada/ping")).StatusCode);
    }

    private sealed class RelojFijo : TimeProvider
    {
        private readonly DateTimeOffset _ahora = new(2026, 12, 3, 10, 0, 5, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _ahora;
    }

    [Fact]
    public async Task DemasiadasLlavesInvalidasFrenanLaIp()
    {
        var admin = await api.CuentaNuevaAsync();
        var creada = await CrearAsync(admin);

        // Reloj fijo: los 3 fallos caen siempre en el mismo minuto.
        await using var fabrica = api.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddSingleton(new FrenoLlavesInvalidas(3, new RelojFijo()))));
        var intruso = Herramienta(fabrica, "hc_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA");
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await intruso.GetAsync("/entrada/ping")).StatusCode);

        // Desde la misma IP, ni siquiera una llave válida pasa hasta el minuto siguiente.
        var frenada = await Herramienta(fabrica, creada.Llave).GetAsync("/entrada/ping");
        Assert.Equal(HttpStatusCode.TooManyRequests, frenada.StatusCode);
        Assert.NotNull(frenada.Headers.RetryAfter);
    }
}
