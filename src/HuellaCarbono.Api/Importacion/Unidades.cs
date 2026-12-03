using System.Globalization;
using System.Text;

namespace HuellaCarbono.Api.Importacion;

// Nombres de unidad que se aceptan en archivos y facturas → unidad que entiende el motor.
// La comparten la importación CSV/Excel y el lector de DTE, para que una misma unidad se entienda igual.
public static class Unidades
{
    private static readonly Dictionary<string, string> Alias = new()
    {
        ["l"] = "l", ["lt"] = "l", ["lts"] = "l", ["litro"] = "l", ["litros"] = "l",
        ["gal"] = "gal", ["galon"] = "gal", ["galones"] = "gal",
        ["m3"] = "m3", ["m³"] = "m3",
        ["kwh"] = "kwh", ["mwh"] = "mwh", ["gj"] = "gj", ["mmbtu"] = "mmbtu",
        ["km"] = "km", ["mi"] = "mi", ["milla"] = "mi", ["millas"] = "mi",
        ["kg"] = "kg", ["t"] = "t", ["ton"] = "t", ["tonelada"] = "t", ["toneladas"] = "t", ["lb"] = "lb",
        ["usd"] = "usd", ["us$"] = "usd",
    };

    // Sin tildes, en minúsculas y sin espacios: «Litros», «LTS» y «kWh » se reconocen.
    public static string? Normalizar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var limpio = new StringBuilder();
        foreach (var c in texto.Trim().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && !char.IsWhiteSpace(c))
                limpio.Append(char.ToLowerInvariant(c));
        return Alias.GetValueOrDefault(limpio.ToString());
    }
}
