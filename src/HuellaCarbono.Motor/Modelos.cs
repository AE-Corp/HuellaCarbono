namespace HuellaCarbono.Motor;

public enum MetodoAlcance2 { Ubicacion, Mercado }

public sealed record Factor(
    long Id,
    int CategoriaId,
    string UnidadActividad,
    decimal KgCo2e,
    DateOnly VigenteDesde,
    DateOnly? VigenteHasta = null,
    string? Region = null,
    decimal KgCo2 = 0,
    decimal KgCh4 = 0,
    decimal KgN2o = 0,
    // null = catálogo común; con valor = factor propio de esa organización.
    long? OrganizacionId = null);

// Alcance: "1", "2" o "3"
public sealed record Registro(
    long Id,
    int CategoriaId,
    string Alcance,
    decimal Cantidad,
    string Unidad,
    DateOnly FechaInicio);

public sealed record Resultado(
    long RegistroId,
    long FactorId,
    MetodoAlcance2? MetodoAlcance2,
    decimal CantidadNormalizada,
    decimal KgCo2e);

// Por qué no hay unidades aplicables: la categoría no tiene factores, ninguno es de la región
// de la instalación, o ninguno está vigente a la fecha.
public enum MotivoSinFactor { Categoria, Region, Fecha }

public sealed record UnidadesFactor(IReadOnlyList<string> Unidades, MotivoSinFactor? Motivo);

public sealed class ErrorUnidadException(string mensaje) : Exception(mensaje);

public sealed class ErrorCalculoException(string mensaje) : Exception(mensaje);
