namespace HuellaCarbono.Motor;

public static class ConversorUnidades
{
    // Conversiones directas (desde, hacia) -> multiplicador; la inversa se deriva sola.
    private static readonly Dictionary<(string, string), decimal> Conversiones = new()
    {
        [("gal", "l")] = 3.78541m,
        [("m3", "l")] = 1000m,
        [("mwh", "kwh")] = 1000m,
        [("gj", "kwh")] = 277.7778m,
        [("mi", "km")] = 1.609344m,
        [("t", "kg")] = 1000m,
        [("lb", "kg")] = 0.45359237m,
    };

    public static bool TryConvertir(decimal cantidad, string desde, string hacia, out decimal resultado)
    {
        var d = desde.ToLowerInvariant();
        var h = hacia.ToLowerInvariant();
        if (d == h) { resultado = cantidad; return true; }
        if (Conversiones.TryGetValue((d, h), out var directa)) { resultado = cantidad * directa; return true; }
        if (Conversiones.TryGetValue((h, d), out var inversa)) { resultado = cantidad / inversa; return true; }
        resultado = 0;
        return false;
    }

    // Unidades en que se puede registrar una actividad cuyo factor está en `unidadFactor`:
    // la misma y las que tienen conversión directa a ella. En minúsculas y ordenadas.
    public static IReadOnlyList<string> UnidadesCompatibles(string unidadFactor) =>
        UnidadesCompatibles([unidadFactor]);

    public static IReadOnlyList<string> UnidadesCompatibles(IEnumerable<string> unidadesFactor)
    {
        var resultado = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var unidad in unidadesFactor)
        {
            var u = unidad.ToLowerInvariant();
            resultado.Add(u);
            foreach (var (desde, hacia) in Conversiones.Keys)
            {
                if (hacia == u) resultado.Add(desde);
                if (desde == u) resultado.Add(hacia);
            }
        }
        return resultado.ToList();
    }

    public static decimal Convertir(decimal cantidad, string desde, string hacia) =>
        TryConvertir(cantidad, desde, hacia, out var r)
            ? r
            : throw new ErrorUnidadException($"No hay conversión de '{desde}' a '{hacia}'");
}
