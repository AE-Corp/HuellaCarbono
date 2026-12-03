using System.Globalization;
using System.Text;

namespace HuellaCarbono.Api.Facturas;

// Forma de comparar textos de facturas y reglas: sin tildes, en minúsculas y con espacios simples.
// «DIÉSEL  B1» y «diesel b1» quedan iguales.
public static class TextoNormalizado
{
    public static string De(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return "";
        var sb = new StringBuilder(texto.Length);
        var espacio = false;
        foreach (var c in texto.Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsWhiteSpace(c))
            {
                espacio = true;
                continue;
            }
            if (espacio && sb.Length > 0) sb.Append(' ');
            espacio = false;
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    // Para códigos (N.º de cliente): además sin espacios.
    public static string Codigo(string? texto) => De(texto).Replace(" ", "");
}
