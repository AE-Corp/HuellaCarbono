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

    // Reglas de aplicabilidad de un factor, compartidas por SeleccionarFactor y UnidadesAplicables.
    private static bool VigenteEn(Factor f, DateOnly fecha) =>
        f.VigenteDesde <= fecha && (f.VigenteHasta is null || f.VigenteHasta >= fecha);

    private static bool AplicaARegion(Factor f, string? region) => f.Region is null || f.Region == region;

    // Factor vigente a la fecha del registro con unidad convertible.
    // Prefiere el factor propio de la organización sobre el del catálogo común (quien llama entrega solo
    // el catálogo común y los factores de la organización del registro); luego el regional sobre el genérico, luego el que está en la misma unidad del registro
    // (sin conversión: p. ej. litros de GNC frente a m³ de gas natural) y luego el más reciente.
    public static Factor? SeleccionarFactor(IEnumerable<Factor> factores, Registro registro, string? region = null) =>
        factores
            .Where(f => f.CategoriaId == registro.CategoriaId
                && VigenteEn(f, registro.FechaInicio)
                && AplicaARegion(f, region)
                && ConversorUnidades.TryConvertir(1m, registro.Unidad, f.UnidadActividad, out _))
            .OrderByDescending(f => f.OrganizacionId is not null)
            .ThenByDescending(f => f.Region is not null)
            .ThenByDescending(f => string.Equals(f.UnidadActividad, registro.Unidad, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(f => f.VigenteDesde)
            .FirstOrDefault();

    // Unidades con las que un registro de esa categoría, fecha y región encontrará factor al calcular.
    // Si no hay ninguna, Motivo dice qué falta: factores de la categoría, de la región o vigentes a la fecha.
    public static UnidadesFactor UnidadesAplicables(IEnumerable<Factor> factores, int categoriaId, DateOnly fecha, string? region)
    {
        var deCategoria = factores.Where(f => f.CategoriaId == categoriaId).ToList();
        var aplicables = deCategoria.Where(f => AplicaARegion(f, region) && VigenteEn(f, fecha)).ToList();
        if (aplicables.Count > 0)
            return new(ConversorUnidades.UnidadesCompatibles(aplicables.Select(f => f.UnidadActividad)), null);

        var motivo = deCategoria.Count == 0 ? MotivoSinFactor.Categoria
            : !deCategoria.Any(f => AplicaARegion(f, region)) ? MotivoSinFactor.Region
            : MotivoSinFactor.Fecha;
        return new([], motivo);
    }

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
