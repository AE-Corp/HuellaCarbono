using System.Security.Cryptography;

namespace HuellaCarbono.Api.Seguridad;

// PBKDF2-HMAC-SHA256 con sal aleatoria. Formato guardado: pbkdf2-sha256$iteraciones$sal$hash (Base64).
// Las iteraciones quedan dentro del valor guardado, así se pueden subir más adelante sin romper claves existentes.
public static class HashClave
{
    private const string Prefijo = "pbkdf2-sha256";
    private const int Iteraciones = 600_000; // recomendación OWASP para PBKDF2-HMAC-SHA256
    private const int BytesSal = 16;
    private const int BytesHash = 32;

    public static string Crear(string clave)
    {
        var sal = RandomNumberGenerator.GetBytes(BytesSal);
        var hash = Rfc2898DeriveBytes.Pbkdf2(clave, sal, Iteraciones, HashAlgorithmName.SHA256, BytesHash);
        return $"{Prefijo}${Iteraciones}${Convert.ToBase64String(sal)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verificar(string clave, string guardado)
    {
        var partes = guardado.Split('$');
        if (partes.Length != 4 || partes[0] != Prefijo || !int.TryParse(partes[1], out var iteraciones) || iteraciones < 1)
            return false;

        byte[] sal, esperado;
        try
        {
            sal = Convert.FromBase64String(partes[2]);
            esperado = Convert.FromBase64String(partes[3]);
        }
        catch (FormatException)
        {
            return false;
        }
        if (esperado.Length == 0) return false;

        var calculado = Rfc2898DeriveBytes.Pbkdf2(clave, sal, iteraciones, HashAlgorithmName.SHA256, esperado.Length);
        return CryptographicOperations.FixedTimeEquals(calculado, esperado);
    }

    // Hash de relleno: se verifica contra él cuando el usuario no existe, para que
    // el tiempo de respuesta no revele si un correo está registrado.
    private static readonly Lazy<string> Relleno = new(() => Crear("relleno-sin-uso-real"));
    public static string HashRelleno => Relleno.Value;
}
