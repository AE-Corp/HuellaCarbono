using System.Security.Claims;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.RateLimiting;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuth(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth");

        auth.MapPost("/login", Login).RequireRateLimiting("auth");
        auth.MapPost("/registro", Registro).RequireRateLimiting("auth");
        auth.MapPost("/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync();
            return Results.NoContent();
        }).RequireAuthorization();
        auth.MapGet("/yo", Yo).RequireAuthorization();
        auth.MapPost("/cambiar-clave", CambiarClave).RequireAuthorization().RequireRateLimiting("auth");
    }

    private static async Task<IResult> Login(CredencialesLogin c, HttpContext http, NpgsqlDataSource ds)
    {
        var email = Validaciones.NormalizarEmail(c.Email);
        var clave = c.Clave ?? "";
        var fila = email is null ? null : await RepoUsuarios.PorEmailAsync(ds, email);

        var bloqueada = fila?.BloqueadoHasta is { } hasta && hasta > DateTime.UtcNow;
        // El usuario técnico de una conexión nunca inicia sesión (la conexión usa su llave en /entrada).
        var puedeIntentar = fila is { Activo: true } && fila.Rol != Roles.Conexion && !bloqueada && clave.Length <= 128;

        // Siempre se calcula un hash (real o de relleno) para que el tiempo no delate si el correo existe.
        var coincide = HashClave.Verificar(clave, puedeIntentar ? fila!.Hash : HashClave.HashRelleno);

        if (!puedeIntentar || !coincide)
        {
            if (puedeIntentar) await RepoUsuarios.RegistrarFalloAsync(ds, fila!.Id);
            return Resp.Error(401, "credenciales",
                "Correo o contraseña incorrectos. Tras varios intentos fallidos la cuenta se bloquea unos minutos.");
        }

        await RepoUsuarios.RegistrarAccesoAsync(ds, fila!.Id);
        await http.SignInAsync(Sesion.CrearPrincipal(fila));
        return Results.Ok(Sesion.Dto(fila));
    }

    private static async Task<IResult> Registro(NuevaCuenta c, HttpContext http, NpgsqlDataSource ds, IConfiguration config)
    {
        if (!config.GetValue("Auth:RegistroAbierto", true))
            return Resp.Error(403, "registro_cerrado", "El registro de cuentas nuevas está desactivado.");

        var email = Validaciones.NormalizarEmail(c.Email);
        var error = Validaciones.ErrorTexto(c.Organizacion, "El nombre de la organización", 2, 120)
            ?? Validaciones.ErrorTexto(c.Nombre, "Tu nombre", 2, 100)
            ?? (email is null ? "Ingresa un correo válido." : null)
            ?? (c.Pais is { Length: 2 } p && p.All(char.IsAsciiLetterUpper) ? null : "Elige un país.")
            ?? (email is null ? null : Validaciones.ErrorClave(c.Clave, email));
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);

        var id = await RepoUsuarios.CrearCuentaAsync(ds, c.Organizacion!.Trim(), c.Pais!, c.Nombre!.Trim(),
            email!, HashClave.Crear(c.Clave!));
        if (id is null) return Resp.Error(409, "correo_en_uso", "Ya existe una cuenta con ese correo.");

        var fila = (await RepoUsuarios.PorIdAsync(ds, id.Value))!;
        await http.SignInAsync(Sesion.CrearPrincipal(fila));
        return Results.Created("/api/v1/auth/yo", Sesion.Dto(fila));
    }

    private static async Task<IResult> Yo(ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var fila = await RepoUsuarios.PorIdAsync(ds, user.Usuario().Id);
        return fila is null ? Results.Unauthorized() : Results.Ok(Sesion.Dto(fila));
    }

    private static async Task<IResult> CambiarClave(CambioClave c, ClaimsPrincipal user, HttpContext http, NpgsqlDataSource ds)
    {
        var fila = await RepoUsuarios.PorIdAsync(ds, user.Usuario().Id);
        if (fila is null) return Results.Unauthorized();

        if (string.IsNullOrEmpty(c.ClaveActual) || c.ClaveActual.Length > 128 || !HashClave.Verificar(c.ClaveActual, fila.Hash))
            return Resp.Error(400, "clave_actual", "La contraseña actual no es correcta.");

        var error = Validaciones.ErrorClave(c.ClaveNueva, fila.Email);
        if (error is not null) return Resp.Error(400, "clave_invalida", error);
        if (c.ClaveNueva == c.ClaveActual)
            return Resp.Error(400, "clave_repetida", "La contraseña nueva debe ser distinta de la actual.");

        // Sube la versión de sesión: las demás sesiones abiertas de este usuario dejan de ser válidas.
        var version = await RepoUsuarios.ActualizarClaveAsync(ds, fila.Id, HashClave.Crear(c.ClaveNueva!), false);
        var actualizada = fila with { Version = version, DebeCambiarClave = false };
        await http.SignInAsync(Sesion.CrearPrincipal(actualizada));
        return Results.Ok(Sesion.Dto(actualizada));
    }
}
