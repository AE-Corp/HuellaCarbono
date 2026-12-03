using System.Security.Cryptography;
using System.Text;

namespace HuellaCarbono.Api.Seguridad;

// Llave secreta de una conexión: "hc_" + 32 bytes aleatorios en base64url (46 caracteres).
// Tiene 256 bits de entropía, así que basta un SHA-256 para guardarla (no hace falta PBKDF2: no se puede
// adivinar) y se busca por ese hash en un índice. Solo se muestra al crearla o rotarla.
public sealed record LlaveConexion(string Texto, string Hash, string Prefijo)
{
    public const string Inicio = "hc_";
    private const int BytesAleatorios = 32;
    public const int Largo = 46;          // "hc_" + 43 caracteres base64url sin relleno
    private const int LargoPrefijo = 8;

    public static LlaveConexion Generar()
    {
        var texto = Inicio + Convert.ToBase64String(RandomNumberGenerator.GetBytes(BytesAleatorios))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return new LlaveConexion(texto, CalcularHash(texto), texto[..LargoPrefijo]);
    }

    public static string CalcularHash(string llave) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(llave)));

    // Descarta sin tocar la base lo que no puede ser una llave.
    public static bool FormatoValido(string? llave) =>
        llave is { Length: Largo }
        && llave.StartsWith(Inicio, StringComparison.Ordinal)
        && llave.AsSpan(Inicio.Length).IndexOfAnyExcept(CaracteresBase64Url) < 0;

    private static readonly System.Buffers.SearchValues<char> CaracteresBase64Url =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");
}
