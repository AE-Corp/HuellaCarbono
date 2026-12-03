using System.Security.Claims;
using HuellaCarbono.Api.Datos;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace HuellaCarbono.Api.Seguridad;

public static class Roles
{
    public const string Admin = "admin";
    public const string Analista = "analista";
    public const string Revisor = "revisor";
    public const string Auditor = "auditor";
    // Roles que se pueden asignar a personas.
    public static readonly string[] Todos = [Admin, Analista, Revisor, Auditor];
    // Usuario técnico de una conexión (herramienta externa): no inicia sesión ni aparece en «Usuarios».
    public const string Conexion = "conexion";
}

public sealed record UsuarioActual(long Id, long OrganizacionId, string Rol);

public static class ClaimsExtensiones
{
    public const string ClaimOrg = "org";
    public const string ClaimVersion = "ver";
    public const string ClaimCambiarClave = "cambiar_clave";

    public static UsuarioActual Usuario(this ClaimsPrincipal p) => new(
        long.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)!),
        long.Parse(p.FindFirstValue(ClaimOrg)!),
        p.FindFirstValue(ClaimTypes.Role)!);
}

public static class Sesion
{
    public static ClaimsPrincipal CrearPrincipal(FilaUsuario u)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, u.Id.ToString()),
            new(ClaimTypes.Name, u.Nombre),
            new(ClaimTypes.Email, u.Email),
            new(ClaimTypes.Role, u.Rol),
            new(ClaimsExtensiones.ClaimOrg, u.OrganizacionId.ToString()),
            new(ClaimsExtensiones.ClaimVersion, u.Version.ToString()),
            new(ClaimsExtensiones.ClaimCambiarClave, u.DebeCambiarClave ? "true" : "false"),
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    public static object Dto(FilaUsuario u) => new
    {
        id = u.Id,
        nombre = u.Nombre,
        email = u.Email,
        rol = u.Rol,
        organizacion = new
        {
            id = u.OrganizacionId,
            nombre = u.OrganizacionNombre,
            // La versión en la URL evita que el navegador muestre un logo anterior guardado en caché.
            logo = u.LogoActualizado is { } v ? $"/api/v1/organizacion/logo?v={v.Ticks}" : null,
        },
        debeCambiarClave = u.DebeCambiarClave,
    };
}
