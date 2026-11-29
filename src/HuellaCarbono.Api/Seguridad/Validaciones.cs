using System.Net.Mail;

namespace HuellaCarbono.Api.Seguridad;

public static class Validaciones
{
    private static readonly HashSet<string> ClavesComunes = new(StringComparer.OrdinalIgnoreCase)
    {
        "1234567890", "12345678901", "0123456789", "qwertyuiop", "password12", "password123",
        "contraseña1", "contrasena1", "abcdefghij", "1111111111", "0000000000", "iloveyou12",
    };

    // Devuelve el correo en minúsculas, o null si no es válido.
    public static string? NormalizarEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var valor = email.Trim().ToLowerInvariant();
        if (valor.Length > 254) return null;
        try
        {
            return new MailAddress(valor).Address == valor ? valor : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static string? ErrorClave(string? clave, string email)
    {
        if (string.IsNullOrEmpty(clave) || clave.Length < 10)
            return "La contraseña debe tener al menos 10 caracteres.";
        if (clave.Length > 128)
            return "La contraseña no puede superar los 128 caracteres.";
        if (string.Equals(clave, email, StringComparison.OrdinalIgnoreCase))
            return "La contraseña no puede ser igual al correo.";
        if (ClavesComunes.Contains(clave) || clave.Distinct().Count() == 1)
            return "Esa contraseña es demasiado común. Elige otra.";
        return null;
    }

    public static string? ErrorTexto(string? valor, string campo, int minimo, int maximo)
    {
        var largo = valor?.Trim().Length ?? 0;
        return largo < minimo || largo > maximo
            ? $"{campo} debe tener entre {minimo} y {maximo} caracteres."
            : null;
    }
}
