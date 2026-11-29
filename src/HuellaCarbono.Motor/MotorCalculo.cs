namespace HuellaCarbono.Motor;

// Motor de cálculo: actividad × factor = kg CO2e.
public static class MotorCalculo
{
    // Potencial de calentamiento global a 100 años (IPCC AR5). Agregar AR6 aquí si se necesita.
    private static readonly Dictionary<string, (decimal Co2, decimal Ch4, decimal N2o)> Gwp = new()
    {
        ["AR5"] = (1m, 28m, 265m),
    };

    // Si el factor trae gases por separado se recalcula con GWP; si no, se usa KgCo2e.
    public static decimal KgCo2ePorUnidad(Factor factor, string versionGwp = "AR5")
    {
        if (factor.KgCo2 == 0 && factor.KgCh4 == 0 && factor.KgN2o == 0)
            return factor.KgCo2e;
        var g = Gwp[versionGwp];
        return factor.KgCo2 * g.Co2 + factor.KgCh4 * g.Ch4 + factor.KgN2o * g.N2o;
    }

    // Factor vigente a la fecha del registro con unidad convertible.
    // Prefiere el factor regional sobre el genérico y el más reciente.
    public static Factor? SeleccionarFactor(IEnumerable<Factor> factores, Registro registro, string? region = null) =>
        factores
            .Where(f => f.CategoriaId == registro.CategoriaId
                && f.VigenteDesde <= registro.FechaInicio
                && (f.VigenteHasta is null || f.VigenteHasta >= registro.FechaInicio)
                && (f.Region is null || f.Region == region)
                && ConversorUnidades.TryConvertir(1m, registro.Unidad, f.UnidadActividad, out _))
            .OrderByDescending(f => f.Region is not null)
            .ThenByDescending(f => f.VigenteDesde)
            .FirstOrDefault();

    public static Resultado Calcular(Registro registro, Factor factor,
        MetodoAlcance2? metodoAlcance2 = null, string versionGwp = "AR5")
    {
        if (registro.Alcance == "2" && metodoAlcance2 is null)
            throw new ErrorCalculoException("El Alcance 2 requiere método Ubicacion o Mercado");
        if (registro.Cantidad < 0)
            throw new ErrorCalculoException("La cantidad no puede ser negativa");

        var normalizada = ConversorUnidades.Convertir(registro.Cantidad, registro.Unidad, factor.UnidadActividad);
        var kg = Math.Round(normalizada * KgCo2ePorUnidad(factor, versionGwp), 4, MidpointRounding.AwayFromZero);
        return new Resultado(registro.Id, factor.Id, metodoAlcance2, normalizada, kg);
    }
}
