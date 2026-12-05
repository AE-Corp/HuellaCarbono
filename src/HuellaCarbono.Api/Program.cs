using System.Security.Claims;
using System.Threading.RateLimiting;
using HuellaCarbono.Api;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Endpoints;
using HuellaCarbono.Api.Seguridad;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
// Por defecto solo escucha en este equipo. Para probar la app móvil desde un teléfono en la misma red:
//   dotnet run --project src/HuellaCarbono.Api -- --Api:Urls=http://0.0.0.0:5080
builder.WebHost.UseUrls(builder.Configuration["Api:Urls"] ?? "http://localhost:5080");

var cadena = builder.Configuration.GetConnectionString("Huella")
    ?? throw new InvalidOperationException("Falta ConnectionStrings:Huella");
var fuente = NpgsqlDataSource.Create(cadena);
builder.Services.AddSingleton(fuente);

// Sesión por cookie HttpOnly: el navegador la envía sola y el JavaScript de la página nunca ve el token.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "huella.sesion";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        // En producción (HTTPS) usar CookieSecurePolicy.Always.
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = true;

        // Una API responde con códigos, no redirige a una página de login.
        o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };

        // En cada petición se confirma que el usuario sigue activo y que su sesión no fue invalidada
        // (cambio de contraseña, de rol o desactivación).
        o.Events.OnValidatePrincipal = async ctx =>
        {
            var datos = ctx.HttpContext.RequestServices.GetRequiredService<NpgsqlDataSource>();
            var vigente = long.TryParse(ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
                && int.TryParse(ctx.Principal?.FindFirstValue(ClaimsExtensiones.ClaimVersion), out var version)
                && await RepoUsuarios.SesionVigenteAsync(datos, id, version);
            if (!vigente)
            {
                ctx.RejectPrincipal();
                await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    })
    // Llave de conexión para herramientas externas. Solo se usa en /entrada (política "Conexion"):
    // el resto de la API sigue autenticando solo con la cookie, así que una llave no sirve allí.
    .AddScheme<AuthenticationSchemeOptions, AutenticacionConexion>(AutenticacionConexion.Esquema, null);
// Conexiones de tipo «lectura»: Huella lee la base del cliente cada N minutos (SPEC-conexion-lectura.md).
builder.Services.AddSingleton<HuellaCarbono.Api.Facturas.ServicioLectura>();
builder.Services.AddHostedService<HuellaCarbono.Api.Facturas.LectorEnSegundoPlano>();
// Procesamiento automático: lo recibido se convierte en registros con las reglas de facturas.
builder.Services.AddSingleton<HuellaCarbono.Api.Facturas.ServicioProcesamiento>();
builder.Services.AddHostedService<HuellaCarbono.Api.Facturas.ProcesadorEnSegundoPlano>();
builder.Services.AddSingleton(new FrenoLlavesInvalidas(
    builder.Configuration.GetValue("Entrada:LlavesInvalidasPorMinuto", 30), TimeProvider.System));

// Si el usuario debe cambiar su contraseña temporal, solo puede usar los endpoints /auth.
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Sesion", p => p.RequireAuthenticatedUser()
        .RequireClaim(ClaimsExtensiones.ClaimCambiarClave, "false"))
    .AddPolicy("Escritura", p => p.RequireAuthenticatedUser()
        .RequireClaim(ClaimsExtensiones.ClaimCambiarClave, "false")
        .RequireRole(Roles.Admin, Roles.Analista))
    .AddPolicy("Admin", p => p.RequireAuthenticatedUser()
        .RequireClaim(ClaimsExtensiones.ClaimCambiarClave, "false")
        .RequireRole(Roles.Admin))
    .AddPolicy("Revision", p => p.RequireAuthenticatedUser()
        .RequireClaim(ClaimsExtensiones.ClaimCambiarClave, "false")
        .RequireRole(Roles.Revisor))
    .AddPolicy("Auditoria", p => p.RequireAuthenticatedUser()
        .RequireClaim(ClaimsExtensiones.ClaimCambiarClave, "false")
        .RequireRole(Roles.Admin, Roles.Auditor))
    .AddPolicy(AutenticacionConexion.Politica, p => p.AddAuthenticationSchemes(AutenticacionConexion.Esquema)
        .RequireAuthenticatedUser()
        .RequireRole(Roles.Conexion)
        .RequireClaim(AutenticacionConexion.ClaimConexion));

// Freno a la fuerza bruta: máximo 10 intentos por minuto y por dirección IP en login, registro y cambio de contraseña.
// Auth:IntentosPorMinuto permite cambiarlo (las pruebas de integración lo suben).
var intentosPorMinuto = builder.Configuration.GetValue("Auth:IntentosPorMinuto", 10);
// Herramientas externas: Entrada:PeticionesPorMinuto por conexión (120 por defecto).
var peticionesPorConexion = builder.Configuration.GetValue("Entrada:PeticionesPorMinuto", 120);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = intentosPorMinuto, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Corre después de la autorización, así que el usuario ya es la conexión autenticada.
    o.AddPolicy(AutenticacionConexion.LimitePeticiones, http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.FindFirstValue(AutenticacionConexion.ClaimConexion) ?? "sin-conexion",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = peticionesPorConexion, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.OnRejected = async (ctx, token) =>
    {
        if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var espera))
            ctx.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(espera.TotalSeconds)).ToString();
        await ctx.HttpContext.Response.WriteAsJsonAsync(new
        {
            codigo = "demasiadas_peticiones",
            mensaje = "Demasiadas peticiones. Espera un minuto e inténtalo de nuevo.",
        }, token);
    };
});

var app = builder.Build();

// Defensa contra CSRF además de SameSite: toda petición que modifica datos debe traer esta cabecera.
// Un sitio externo no puede enviarla sin permiso de CORS (que esta API no concede).
app.Use(async (ctx, next) =>
{
    var metodo = ctx.Request.Method;
    var modifica = !(HttpMethods.IsGet(metodo) || HttpMethods.IsHead(metodo) || HttpMethods.IsOptions(metodo));
    if (modifica && ctx.Request.Path.StartsWithSegments("/api") && ctx.Request.Headers["X-Requested-With"] != "huella-web")
    {
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        await ctx.Response.WriteAsJsonAsync(new { codigo = "cabecera_requerida", mensaje = "Falta la cabecera X-Requested-With: huella-web" });
        return;
    }
    await next();
});

// Quien acumula llaves inválidas desde una IP queda frenado en /entrada hasta el minuto siguiente.
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/entrada"))
    {
        var freno = ctx.RequestServices.GetRequiredService<FrenoLlavesInvalidas>();
        if (freno.Frenada(ctx.Connection.RemoteIpAddress?.ToString()))
        {
            ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            ctx.Response.Headers.RetryAfter = freno.SegundosParaReintentar.ToString();
            await ctx.Response.WriteAsJsonAsync(new
            {
                codigo = "demasiados_intentos",
                mensaje = "Demasiadas llaves inválidas desde esta dirección. Espera un minuto.",
            });
            return;
        }
    }
    await next();
});

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/salud", () => Results.Ok(new { estado = "ok" }));

var api = app.MapGroup("/api/v1");
api.MapAuth();
api.MapUsuarios();
api.MapInstalaciones();
api.MapInventario();
api.MapTrazabilidad();
api.MapEvidencias();
api.MapDashboard();
api.MapAuditoria();
api.MapFactores();
api.MapCierrePeriodo();
api.MapImportacion();
api.MapOrganizacion();
api.MapMetas();
api.MapConexiones();
api.MapReglas();
app.MapEntrada();

if (app.Environment.IsDevelopment())
    await Arranque.PrepararUsuarioDemoAsync(fuente, app.Configuration, app.Logger);

app.Run();

// Visible para las pruebas de integración (WebApplicationFactory<Program>).
public partial class Program;
