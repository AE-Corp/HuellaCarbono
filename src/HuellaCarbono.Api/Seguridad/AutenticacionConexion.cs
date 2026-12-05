using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Encodings.Web;
using HuellaCarbono.Api.Datos;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Npgsql;

namespace HuellaCarbono.Api.Seguridad;

// Autenticación de herramientas externas en /entrada/*: cabecera "Authorization: Bearer hc_…".
// El principal tiene los mismos claims que una sesión (usuario técnico, organización, rol) más el id de la
// conexión, para que el resto del código use user.Usuario() igual que con una persona.
public sealed class AutenticacionConexion(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    NpgsqlDataSource ds, FrenoLlavesInvalidas freno)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Esquema = "Conexion";
    public const string Politica = "Conexion";
    public const string ClaimConexion = "conexion";
    public const string LimitePeticiones = "conexion";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var cabecera = Request.Headers.Authorization.ToString();
        if (string.IsNullOrEmpty(cabecera)) return Fallo();
        var llave = cabecera.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? cabecera[7..].Trim() : null;
        if (!LlaveConexion.FormatoValido(llave)) return Fallo();

        // La conexión y su usuario técnico deben estar activos. ultimo_uso se escribe como máximo una vez
        // por minuto para no hacer una escritura en cada petición.
        await using var cmd = ds.Comando(
            "with c as (" +
            "  select c.id, c.organizacion_id, c.usuario_id, c.nombre from conexion c " +
            "  join usuario u on u.id = c.usuario_id and u.activo " +
            "  where c.hash_llave = @h and c.activa), " +
            "uso as (update conexion set ultimo_uso = now() where id = (select id from c) " +
            "  and (ultimo_uso is null or ultimo_uso < now() - interval '1 minute')) " +
            "select id, organizacion_id, usuario_id, nombre from c",
            ("h", LlaveConexion.CalcularHash(llave!)));
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return Fallo();

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, r.GetInt64(2).ToString()),
            new Claim(ClaimTypes.Name, r.GetString(3)),
            new Claim(ClaimTypes.Role, Roles.Conexion),
            new Claim(ClaimsExtensiones.ClaimOrg, r.GetInt64(1).ToString()),
            new Claim(ClaimsExtensiones.ClaimCambiarClave, "false"),
            new Claim(ClaimConexion, r.GetInt64(0).ToString()),
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Esquema));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Esquema));
    }

    private AuthenticateResult Fallo()
    {
        freno.RegistrarFallo(Context.Connection.RemoteIpAddress?.ToString());
        return AuthenticateResult.Fail("llave_invalida");
    }

    // Un único 401 para cualquier llave inválida: no se revela si faltaba, estaba mal formada o revocada.
    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Bearer";
        await Response.WriteAsJsonAsync(new
        {
            codigo = "llave_invalida",
            mensaje = "Falta la llave de la conexión o no es válida. Envíala en la cabecera «Authorization: Bearer <llave>».",
        });
    }

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        await Response.WriteAsJsonAsync(new { codigo = "sin_permiso", mensaje = "La conexión no tiene permiso para esta acción." });
    }
}

// Freno a quien prueba llaves al azar: tras N llaves inválidas en un minuto desde la misma IP, /entrada
// responde 429 hasta que termine ese minuto. Se lleva en memoria (una sola instancia de la API).
public sealed class FrenoLlavesInvalidas(int maximoPorMinuto, TimeProvider reloj)
{
    private readonly ConcurrentDictionary<string, (long Minuto, int Fallos)> _fallos = new();

    private long MinutoActual => reloj.GetUtcNow().ToUnixTimeSeconds() / 60;

    public void RegistrarFallo(string? ip)
    {
        var minuto = MinutoActual;
        _fallos.AddOrUpdate(ip ?? "desconocida", _ => (minuto, 1),
            (_, previo) => previo.Minuto == minuto ? (minuto, previo.Fallos + 1) : (minuto, 1));
        // Limpieza ocasional para que el diccionario no crezca sin fin.
        if (_fallos.Count > 10_000)
            foreach (var (clave, valor) in _fallos)
                if (valor.Minuto < minuto) _fallos.TryRemove(clave, out _);
    }

    public bool Frenada(string? ip) =>
        _fallos.TryGetValue(ip ?? "desconocida", out var v) && v.Minuto == MinutoActual && v.Fallos >= maximoPorMinuto;

    public int SegundosParaReintentar => 60 - (int)(reloj.GetUtcNow().ToUnixTimeSeconds() % 60);
}
