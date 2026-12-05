using System.Net;
using System.Net.Sockets;

namespace HuellaCarbono.Api.Seguridad;

// Huella corre en la nube y se conecta a bases que indica el administrador: sin este filtro alguien podría usarla
// para llegar a la red interna del proveedor (otras máquinas, el servicio de metadatos con credenciales, la propia
// base de Huella). En producción solo se permiten direcciones públicas. Spec: SPEC-conexion-lectura.md
public static class RedPermitida
{
    private static readonly (IPAddress Red, int Prefijo)[] Reservadas =
    [
        (IPAddress.Parse("0.0.0.0"), 8),          // «esta red»
        (IPAddress.Parse("10.0.0.0"), 8),         // privada
        (IPAddress.Parse("100.64.0.0"), 10),      // NAT del proveedor (CGNAT)
        (IPAddress.Parse("127.0.0.0"), 8),        // loopback
        (IPAddress.Parse("169.254.0.0"), 16),     // link-local; incluye 169.254.169.254 (metadatos de la nube)
        (IPAddress.Parse("172.16.0.0"), 12),      // privada
        (IPAddress.Parse("192.0.0.0"), 24),       // IETF
        (IPAddress.Parse("192.168.0.0"), 16),     // privada
        (IPAddress.Parse("198.18.0.0"), 15),      // pruebas de rendimiento
        (IPAddress.Parse("224.0.0.0"), 4),        // multicast
        (IPAddress.Parse("240.0.0.0"), 4),        // reservada y broadcast
        (IPAddress.Parse("::"), 128),             // sin especificar
        (IPAddress.Parse("::1"), 128),            // loopback
        (IPAddress.Parse("fc00::"), 7),           // privada (ULA); incluye fd00:ec2::254 (metadatos de AWS)
        (IPAddress.Parse("fe80::"), 10),          // link-local
        (IPAddress.Parse("ff00::"), 8),           // multicast
    ];

    public static bool EsReservada(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();   // ::ffff:10.0.0.1 es 10.0.0.1
        return Reservadas.Any(r => r.Red.AddressFamily == ip.AddressFamily && EnRed(ip, r.Red, r.Prefijo));
    }

    private static bool EnRed(IPAddress ip, IPAddress red, int prefijo)
    {
        var a = ip.GetAddressBytes();
        var b = red.GetAddressBytes();
        var bytes = prefijo / 8;
        for (var i = 0; i < bytes; i++)
            if (a[i] != b[i]) return false;
        var resto = prefijo % 8;
        if (resto == 0) return true;
        var mascara = (byte)(0xFF << (8 - resto));
        return (a[bytes] & mascara) == (b[bytes] & mascara);
    }

    // Resuelve el host y devuelve la dirección a la que conectarse. Se conecta a esa IP (no al nombre) para que un
    // DNS que cambie entre la comprobación y la conexión no pueda colar una dirección interna.
    public static async Task<IPAddress> ResolverAsync(string host, bool permitirReservadas, CancellationToken ct)
    {
        IPAddress[] direcciones;
        if (IPAddress.TryParse(host, out var literal)) direcciones = [literal];
        else
        {
            try { direcciones = await Dns.GetHostAddressesAsync(host, ct); }
            catch (SocketException) { throw new ErrorLectura("no_conecta", $"No se encontró el servidor «{host}»."); }
        }
        if (direcciones.Length == 0) throw new ErrorLectura("no_conecta", $"No se encontró el servidor «{host}».");

        // Si cualquiera de las direcciones es interna se rechaza: el sistema podría elegir esa al conectar.
        if (!permitirReservadas && direcciones.Any(EsReservada))
            throw new ErrorLectura("red_no_permitida",
                "Ese servidor está en una red privada o reservada. Huella solo puede leer bases accesibles desde internet.");
        return direcciones.FirstOrDefault(d => d.AddressFamily == AddressFamily.InterNetwork) ?? direcciones[0];
    }
}

// Error esperable al leer una fuente: código estable y mensaje para la persona, sin datos de acceso.
public sealed class ErrorLectura(string codigo, string mensaje) : Exception(mensaje)
{
    public string Codigo { get; } = codigo;
}
