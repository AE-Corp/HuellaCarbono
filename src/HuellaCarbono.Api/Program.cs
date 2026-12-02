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
    });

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
    .AddPolicy("Auditoria", p => p.RequireAuthenticatedUser()
        .RequireClaim(ClaimsExtensiones.ClaimCambiarClave, "false")
        .RequireRole(Roles.Admin, Roles.Auditor));

// Freno a la fuerza bruta: máximo 10 intentos por minuto y por dirección IP en login, registro y cambio de contraseña.
// Auth:IntentosPorMinuto permite cambiarlo (las pruebas de integración lo suben).
var intentosPorMinuto = builder.Configuration.GetValue("Auth:IntentosPorMinuto", 10);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = intentosPorMinuto, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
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

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/salud", () => Results.Ok(new { estado = "ok" }));

var api = app.MapGroup("/api/v1");
api.MapAuth();
api.MapUsuarios();
api.MapInstalaciones();
api.MapInventario();
api.MapAuditoria();
api.MapFactores();
api.MapCierrePeriodo();
api.MapImportacion();
api.MapOrganizacion();

if (app.Environment.IsDevelopment())
    await Arranque.PrepararUsuarioDemoAsync(fuente, app.Configuration, app.Logger);

app.Run();

// Visible para las pruebas de integración (WebApplicationFactory<Program>).
public partial class Program;
