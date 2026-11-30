using System.Globalization;

namespace HuellaCarbono.Api.Exportacion;

// Datos de un período listos para exportar. No depende de la base de datos ni del formato de salida.
public sealed record FilaInforme(
    long Id,
    string Alcance,
    string Categoria,
    string Instalacion,
    DateOnly FechaInicio,
    DateOnly FechaFin,
    decimal Cantidad,
    string Unidad,
    string? ReferenciaDoc,
    string Estado,
    decimal? KgCo2e);   // null = sin cálculo vigente

public sealed record TotalAlcance(string Alcance, string Nombre, int Registros, decimal TCo2e);

public sealed record InformeInventario(
    string Organizacion,
    int Anio,
    bool Bloqueado,
    DateTimeOffset GeneradoEn,
    IReadOnlyList<FilaInforme> Registros)
{
    public static readonly IReadOnlyDictionary<string, string> NombresAlcance = new Dictionary<string, string>
    {
        ["1"] = "Alcance 1 · Emisiones directas",
        ["2"] = "Alcance 2 · Electricidad adquirida",
        ["3"] = "Alcance 3 · Cadena de valor",
    };

    // Siempre los tres alcances, en orden, aunque alguno no tenga registros.
    public IReadOnlyList<TotalAlcance> PorAlcance => NombresAlcance
        .Select(a => new TotalAlcance(a.Key, a.Value,
            Registros.Count(r => r.Alcance == a.Key),
            Registros.Where(r => r.Alcance == a.Key).Sum(r => r.KgCo2e ?? 0m) / 1000m))
        .ToList();

    public decimal TotalTCo2e => Registros.Sum(r => r.KgCo2e ?? 0m) / 1000m;

    public int SinCalculo => Registros.Count(r => r.KgCo2e is null);

    public static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-CL");

    public static string NombreEstado(string estado) => estado switch
    {
        "borrador" => "Borrador",
        "revisado" => "Revisado",
        "aprobado" => "Aprobado",
        "bloqueado" => "Bloqueado",
        _ => estado,
    };
}
