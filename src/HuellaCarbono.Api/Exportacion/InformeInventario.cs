using System.Globalization;

namespace HuellaCarbono.Api.Exportacion;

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
    decimal? KgCo2e,    // null = sin cálculo vigente
    FactorInforme? Factor = null,   // factor del cálculo vigente (null = sin cálculo)
    int Evidencias = 0);            // documentos de respaldo adjuntos al registro

public sealed record FuenteInforme(int Id, string Nombre, int Anio, string Version, string? Url);

public sealed record FactorInforme(string Descripcion, decimal KgCo2e, string Unidad, bool Propio, FuenteInforme Fuente);

// Fuente citada en el informe con su número de referencia ([1], [2]…, por orden de aparición).
// Sin verificar: la usa algún factor del catálogo común y no tiene enlace a un documento oficial.
public sealed record FuenteCitada(int Ref, FuenteInforme Fuente, bool SinVerificar, bool Propia, int Registros);

public sealed record TotalAlcance(string Alcance, string Nombre, int Registros, decimal TCo2e);

public sealed record InformeInventario(
    string Organizacion,
    int Anio,
    bool Bloqueado,
    DateTimeOffset GeneradoEn,
    IReadOnlyList<FilaInforme> Registros,
    DateTimeOffset? CerradoEn = null)   // último cierre del período (solo si está bloqueado)
{
    private readonly IReadOnlyList<FuenteCitada> fuentes = Citar(Registros);

    public IReadOnlyList<FuenteCitada> Fuentes => fuentes;

    public int? RefFuente(FilaInforme fila) =>
        fila.Factor is { } f ? fuentes.First(c => c.Fuente.Id == f.Fuente.Id).Ref : null;

    private static List<FuenteCitada> Citar(IReadOnlyList<FilaInforme> registros) => registros
        .Where(r => r.Factor is not null)
        .GroupBy(r => r.Factor!.Fuente.Id)   // GroupBy conserva el orden de primera aparición
        .Select((g, i) =>
        {
            var fuente = g.First().Factor!.Fuente;
            return new FuenteCitada(i + 1, fuente,
                SinVerificar: fuente.Url is null && g.Any(r => !r.Factor!.Propio),
                Propia: g.All(r => r.Factor!.Propio),
                Registros: g.Count());
        })
        .ToList();

    // «Período 2025 abierto» / «Período 2025 cerrado el 03/12/2026».
    public string EstadoPeriodo => !Bloqueado ? "abierto"
        : CerradoEn is { } c ? $"cerrado el {c.UtcDateTime.ToString(@"dd\/MM\/yyyy", Cultura)}"
        : "cerrado";

    private static readonly IReadOnlyDictionary<string, string> Unidades = new Dictionary<string, string>
    {
        ["kwh"] = "kWh", ["mwh"] = "MWh", ["gj"] = "GJ", ["m3"] = "m³", ["mmbtu"] = "MMBtu", ["usd"] = "USD",
    };

    public static string UnidadVisible(string unidad) =>
        Unidades.TryGetValue(unidad.ToLowerInvariant(), out var u) ? u : unidad;

    public static readonly IReadOnlyDictionary<string, string> NombresAlcance = new Dictionary<string, string>
    {
        ["1"] = "Alcance 1 · Emisiones directas",
        ["2"] = "Alcance 2 · Electricidad adquirida",
        ["3"] = "Alcance 3 · Cadena de valor",
    };

    public IReadOnlyList<TotalAlcance> PorAlcance => NombresAlcance
        .Select(a => new TotalAlcance(a.Key, a.Value,
            Registros.Count(r => r.Alcance == a.Key),
            Registros.Where(r => r.Alcance == a.Key).Sum(r => r.KgCo2e ?? 0m) / 1000m))
        .ToList();

    public decimal TotalTCo2e => Registros.Sum(r => r.KgCo2e ?? 0m) / 1000m;

    public int SinCalculo => Registros.Count(r => r.KgCo2e is null);

    // Registros con al menos un documento de respaldo adjunto.
    public int ConEvidencia => Registros.Count(r => r.Evidencias > 0);

    // «3 de 5 registros tienen documentos de respaldo adjuntos (7 archivos).»
    public string ResumenEvidencias
    {
        get
        {
            var total = Registros.Count;
            var archivos = Registros.Sum(r => r.Evidencias);
            if (archivos == 0)
                return total == 1 ? "El registro no tiene documentos de respaldo adjuntos."
                    : $"Ninguno de los {total} registros tiene documentos de respaldo adjuntos.";
            var verbo = ConEvidencia == 1 ? "tiene" : "tienen";
            return $"{ConEvidencia} de {total} {(total == 1 ? "registro" : "registros")} {verbo} documentos de respaldo " +
                   $"adjuntos ({(archivos == 1 ? "1 archivo" : $"{archivos} archivos")}).";
        }
    }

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
