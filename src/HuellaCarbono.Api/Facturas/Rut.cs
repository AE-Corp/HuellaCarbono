namespace HuellaCarbono.Api.Facturas;

public static class Rut
{
    public static string? Normalizar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var limpio = texto.Trim().Replace(".", "").Replace(" ", "").ToUpperInvariant();
        if (limpio.Length < 3 || limpio[^2] != '-') return null;
        var cuerpo = limpio[..^2];
        if (cuerpo.Length > 9 || !cuerpo.All(char.IsAsciiDigit) || !int.TryParse(cuerpo, out var numero) || numero == 0)
            return null;
        return Digito(numero) == limpio[^1] ? $"{numero}-{limpio[^1]}" : null;
    }

    public static char Digito(int cuerpo)
    {
        int suma = 0, factor = 2;
        for (var n = cuerpo; n > 0; n /= 10)
        {
            suma += n % 10 * factor;
            factor = factor == 7 ? 2 : factor + 1;
        }
        return (11 - suma % 11) switch { 11 => '0', 10 => 'K', var d => (char)('0' + d) };
    }
}
