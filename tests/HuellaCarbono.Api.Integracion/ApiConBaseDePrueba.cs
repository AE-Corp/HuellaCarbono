using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace HuellaCarbono.Api.Integracion;

// Levanta la API en memoria contra una base PostgreSQL temporal creada con los scripts de db/ en orden,
// igual que docker compose en una base nueva. La base se borra al terminar.
// Requiere el PostgreSQL de desarrollo (docker compose up -d). Otra instancia: variable HUELLA_PG_PRUEBAS.
public sealed class ApiConBaseDePrueba : WebApplicationFactory<Program>, IAsyncLifetime
{
    private static readonly string Servidor =
        Environment.GetEnvironmentVariable("HUELLA_PG_PRUEBAS")
        ?? "Host=localhost;Port=5432;Username=postgres;Password=dev";

    private readonly string _base = "huella_prueba_" + Guid.NewGuid().ToString("N")[..12];

    private string Cadena(string baseDeDatos) => $"{Servidor};Database={baseDeDatos};Pooling=false";

    public async Task InitializeAsync()
    {
        await using (var admin = new NpgsqlConnection(Cadena("postgres")))
        {
            await admin.OpenAsync();
            await using var crear = new NpgsqlCommand($"create database {_base}", admin);
            await crear.ExecuteNonQueryAsync();
        }

        await using var conn = new NpgsqlConnection(Cadena(_base));
        await conn.OpenAsync();
        foreach (var script in Directory.GetFiles(Path.Combine(RaizDelRepo(), "db"), "*.sql").Order(StringComparer.Ordinal))
        {
            await using var cmd = new NpgsqlCommand(await File.ReadAllTextAsync(script), conn);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Huella", Cadena(_base));
        // Las pruebas crean muchas cuentas seguidas desde la misma "IP".
        builder.UseSetting("Auth:IntentosPorMinuto", "10000");
        // Las pruebas de conexiones envían llaves inválidas a propósito desde la misma "IP".
        builder.UseSetting("Entrada:LlavesInvalidasPorMinuto", "10000");
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(Cadena("postgres"));
        await admin.OpenAsync();
        await using var borrar = new NpgsqlCommand($"drop database if exists {_base} with (force)", admin);
        await borrar.ExecuteNonQueryAsync();
    }

    // Cliente con su propia cookie de sesión y la cabecera anti-CSRF que exige la API.
    public HttpClient Cliente()
    {
        var c = CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        c.DefaultRequestHeaders.Add("X-Requested-With", "huella-web");
        return c;
    }

    // Conexión directa a la base de prueba, para probar funciones SQL de mantenimiento (db/11).
    public async Task<NpgsqlConnection> ConexionAsync()
    {
        var conn = new NpgsqlConnection(Cadena(_base));
        await conn.OpenAsync();
        return conn;
    }

    public const string Clave = "Clave-de-prueba-2026";

    // Crea una organización nueva con su administrador y devuelve el cliente ya autenticado.
    public async Task<HttpClient> CuentaNuevaAsync(string pais = "CL")
    {
        var c = Cliente();
        var r = await c.PostAsJsonAsync("/api/v1/auth/registro", new
        {
            organizacion = "Org " + Guid.NewGuid().ToString("N")[..6],
            pais,
            nombre = "Admin de prueba",
            email = $"admin-{Guid.NewGuid():N}@prueba.test",
            clave = Clave,
        });
        r.EnsureSuccessStatusCode();
        return c;
    }

    // Crea un usuario con el rol indicado en la organización del administrador y lo deja listo para usar
    // (ya cambió su contraseña temporal).
    public async Task<HttpClient> UsuarioAsync(HttpClient admin, string rol)
    {
        var email = $"{rol}-{Guid.NewGuid():N}@prueba.test";
        var creado = await admin.PostAsJsonAsync("/api/v1/usuarios",
            new { nombre = $"Usuario {rol}", email, rol, claveTemporal = "Temporal-de-prueba-1" });
        creado.EnsureSuccessStatusCode();

        var c = Cliente();
        (await c.PostAsJsonAsync("/api/v1/auth/login", new { email, clave = "Temporal-de-prueba-1" })).EnsureSuccessStatusCode();
        (await c.PostAsJsonAsync("/api/v1/auth/cambiar-clave",
            new { claveActual = "Temporal-de-prueba-1", claveNueva = Clave })).EnsureSuccessStatusCode();
        return c;
    }

    private static string RaizDelRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HuellaCarbono.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }
}

[CollectionDefinition(Nombre)]
public sealed class ColeccionApi : ICollectionFixture<ApiConBaseDePrueba>
{
    public const string Nombre = "API con base de prueba";
}
