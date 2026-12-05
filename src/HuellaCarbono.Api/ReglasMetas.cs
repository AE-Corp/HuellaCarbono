namespace HuellaCarbono.Api;

// Metas de reducción respecto al año base: validación y trayectoria esperada.
// La trayectoria es lineal: del 100 % de las emisiones del año base al (100 − porcentaje) % en el año objetivo.
public static class ReglasMetas
{
    public const int AnioObjetivoMaximo = 2100;
    public const int MaximoMetas = 20;
    public static readonly string[] Alcances = ["1", "2", "3"];

    public static string? ErrorMeta(int anioBase, string? alcance, int anioObjetivo, decimal porcentaje)
    {
        if (alcance is not null && !Alcances.Contains(alcance))
            return "El alcance debe ser 1, 2, 3 o vacío (total de emisiones).";
        if (anioObjetivo <= anioBase || anioObjetivo > AnioObjetivoMaximo)
            return $"El año objetivo debe ser posterior al año base ({anioBase}) y no mayor que {AnioObjetivoMaximo}.";
        if (porcentaje <= 0 || porcentaje > 100)
            return "La reducción debe ser mayor que 0 % y no mayor que 100 %.";
        if (decimal.Round(porcentaje, 2) != porcentaje)
            return "La reducción admite hasta 2 decimales.";
        return null;
    }

    // Fracción de la reducción que debería llevarse en `anio` (0 en el año base, 1 desde el año objetivo).
    // null antes del año base: la meta todavía no aplica.
    public static decimal? Avance(int anioBase, int anioObjetivo, int anio) =>
        anio < anioBase ? null : Math.Min(1m, (decimal)(anio - anioBase) / (anioObjetivo - anioBase));

    // Emisiones máximas esperadas en `anio` para ir en camino a la meta (mismas unidades que `emisionesBase`).
    public static decimal? Esperado(decimal emisionesBase, int anioBase, int anioObjetivo, decimal porcentaje, int anio) =>
        Avance(anioBase, anioObjetivo, anio) is { } avance ? emisionesBase * (1 - porcentaje / 100m * avance) : null;
}
