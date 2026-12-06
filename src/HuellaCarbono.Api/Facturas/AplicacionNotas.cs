using System.Globalization;

namespace HuellaCarbono.Api.Facturas;

// Una nota de crédito o débito recibida que corrige (directa o indirectamente) una factura.
public sealed record NotaRecibida(DocumentoDte Nota, string ClaveReferida, int? CodigoReferencia);

// Resultado de aplicar las notas a los registros de la factura.
// Efectos: por clave de nota aplicada, qué hizo. Fallidas: notas que no se pudieron aplicar (quedan por asignar).
public sealed record ResultadoNotas(
    IReadOnlyList<RegistroPropuesto> Registros,
    NotaRecibida? AnuladaPor,
    IReadOnlyDictionary<string, string> Efectos,
    IReadOnlyDictionary<string, IReadOnlyList<MotivoPendiente>> Fallidas)
{
    public int Aplicadas => Efectos.Count;
}

// Notas de crédito (61, 112) y débito (56, 111): se aplican solas a la factura que corrigen, según el código de
// referencia del SII. 1 anula el documento referido; 2 corrige solo texto (no cambia el consumo); 3 (o sin código)
// corrige montos: las cantidades de sus ítems se restan (crédito) o suman (débito) a los registros de la factura
// con la misma categoría, instalación y unidad. Pura: sin base de datos.
public static class AplicacionNotas
{
    public const int Anula = 1, CorrigeTexto = 2, CorrigeMontos = 3;
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-CL");

    public static bool EsNota(DocumentoDte d) => d.EsNotaDeCredito || d.EsNotaDeDebito;

    // Documento que corrige la nota: la primera referencia a un DTE (tipo conocido y folio numérico), prefiriendo
    // la que trae código de referencia. Las referencias a órdenes de compra, contratos, etc. no cuentan.
    public static (string Clave, int? Codigo)? Referida(DocumentoDte nota)
    {
        if (!EsNota(nota)) return null;
        var candidatas = nota.Referencias
            .Where(r => int.TryParse(r.TipoDocumento, out var tipo) && TiposDte.Existe(tipo)
                        && long.TryParse(r.Folio, out var folio) && folio > 0)
            .OrderBy(r => r.CodigoReferencia is null)
            .ThenBy(r => r.Linea)
            .ToList();
        if (candidatas.Count == 0) return null;
        var r = candidatas[0];
        return ($"{nota.Emisor.Rut}/{int.Parse(r.TipoDocumento)}/{long.Parse(r.Folio!)}", r.CodigoReferencia);
    }

    public static string Nombre(DocumentoDte d) =>
        d.EsNotaDeCredito ? $"la nota de crédito N.º {d.Folio}"
        : d.EsNotaDeDebito ? $"la nota de débito N.º {d.Folio}"
        : $"la factura N.º {d.Folio}";

    public static ResultadoNotas Aplicar(DocumentoDte factura, IReadOnlyList<RegistroPropuesto> registros,
        IReadOnlyList<NotaRecibida> notas, ContextoAsignacion contexto)
    {
        var efectos = new Dictionary<string, string>();
        var fallidas = new Dictionary<string, IReadOnlyList<MotivoPendiente>>();
        var ordenadas = notas.OrderBy(n => n.Nota.FechaEmision).ThenBy(n => n.Nota.Tipo).ThenBy(n => n.Nota.Folio).ToList();
        var anulaciones = Anulaciones(ordenadas);

        // La factura anulada no deja registros; las demás notas quedan sin efecto.
        if (anulaciones.TryGetValue(factura.Clave, out var anuladora))
        {
            foreach (var n in ordenadas)
                efectos[n.Nota.Clave] = n == anuladora
                    ? $"Anula {Nombre(factura)}."
                    : $"Sin efecto: {Nombre(factura)} está anulada por {Nombre(anuladora.Nota)}.";
            return new ResultadoNotas([], anuladora, efectos, fallidas);
        }

        var actuales = registros.ToList();
        foreach (var n in ordenadas)
        {
            var nota = n.Nota;
            if (anulaciones.TryGetValue(nota.Clave, out var quien))
            {
                efectos[nota.Clave] = $"Sin efecto: está anulada por {Nombre(quien.Nota)}.";
                continue;
            }
            if (n.CodigoReferencia == Anula)
            {
                // Anula otra nota (la factura no, ya se vio arriba).
                efectos[nota.Clave] = $"Anula {NombreReferida(n, ordenadas)}.";
                continue;
            }
            if (n.CodigoReferencia == CorrigeTexto)
            {
                efectos[nota.Clave] = "Solo corrige texto: no cambia el consumo.";
                continue;
            }

            // Solo los ítems con cantidad cambian el consumo; los demás corrigen montos en pesos.
            var conCantidad = nota with { Items = nota.Items.Where(i => i.Cantidad is > 0).ToList() };
            if (conCantidad.Items.Count == 0)
            {
                efectos[nota.Clave] = "Solo corrige montos: no cambia el consumo.";
                continue;
            }
            var asignacion = MotorAsignacion.Asignar(conCantidad, contexto);
            if (asignacion.Registros.Count == 0 && asignacion.Pendientes.All(p => p.Codigo == "sin_regla_proveedor")
                && contexto.ReglasProveedor.Any(r => r.RutEmisor == nota.Emisor.Rut))
            {
                efectos[nota.Clave] = "Ningún ítem de la nota coincide con las reglas: no cambia el consumo.";
                continue;
            }
            if (asignacion.Pendientes.Count > 0)
            {
                fallidas[nota.Clave] = asignacion.Pendientes;
                continue;
            }

            var signo = nota.EsNotaDeCredito ? -1m : 1m;
            var prueba = actuales.ToList();
            var cambios = new List<string>();
            MotivoPendiente? error = null;
            foreach (var g in asignacion.Registros)
            {
                var i = prueba.FindIndex(r => r.CategoriaId == g.CategoriaId && r.InstalacionId == g.InstalacionId && r.Unidad == g.Unidad);
                if (i < 0)
                {
                    if (signo < 0)
                    {
                        error = new MotivoPendiente("nota_sin_coincidencia",
                            $"{Mayuscula(Nombre(nota))} descuenta {Cantidad(g)} de una categoría, instalación o unidad que " +
                            $"{Nombre(factura)} no tiene. Ajusta el registro a mano.");
                        break;
                    }
                    // Un cargo que la factura no tenía: registro propio con el número de la nota de débito.
                    var fechas = prueba.FirstOrDefault() ?? g;
                    prueba.Add(g with { FechaInicio = fechas.FechaInicio, FechaFin = fechas.FechaFin,
                        Documento = $"{nota.Tipo}-{nota.Folio} {nota.Emisor.Rut}" });
                }
                else
                {
                    var nueva = prueba[i].Cantidad + signo * g.Cantidad;
                    if (nueva < 0)
                    {
                        error = new MotivoPendiente("ajuste_negativo",
                            $"{Mayuscula(Nombre(nota))} descuenta {Cantidad(g)}, más de lo que queda en {Nombre(factura)} " +
                            $"({prueba[i].Cantidad.ToString("#,##0.###", Cultura)} {g.Unidad}). Revisa la nota con el proveedor.");
                        break;
                    }
                    prueba[i] = prueba[i] with { Cantidad = nueva };
                }
                cambios.Add($"{(signo < 0 ? "resta" : "suma")} {Cantidad(g)}");
            }
            if (error is not null)
            {
                fallidas[nota.Clave] = [error];
                continue;
            }
            actuales = prueba;
            efectos[nota.Clave] = $"{Mayuscula(string.Join(" y ", cambios))} a {Nombre(factura)}.";
        }

        // Una línea que quedó en cero ya no es consumo: su registro se elimina.
        return new ResultadoNotas(actuales.Where(r => r.Cantidad > 0).ToList(), null, efectos, fallidas);
    }

    // Qué documento anula cada nota vigente (una nota anulada no anula nada). Se resuelve hasta estabilizar:
    // una nota de débito puede anular la nota de crédito que anulaba la factura.
    private static Dictionary<string, NotaRecibida> Anulaciones(IReadOnlyList<NotaRecibida> notas)
    {
        var anulan = notas.Where(n => n.CodigoReferencia == Anula).ToList();
        var resultado = new Dictionary<string, NotaRecibida>();
        for (var vuelta = 0; vuelta <= anulan.Count; vuelta++)
        {
            var siguiente = new Dictionary<string, NotaRecibida>();
            foreach (var n in anulan.Where(n => !resultado.ContainsKey(n.Nota.Clave)))
                siguiente.TryAdd(n.ClaveReferida, n);
            if (siguiente.Count == resultado.Count && siguiente.All(kv => resultado.TryGetValue(kv.Key, out var v) && v == kv.Value))
                break;
            resultado = siguiente;
        }
        return resultado;
    }

    private static string NombreReferida(NotaRecibida n, IReadOnlyList<NotaRecibida> notas) =>
        notas.FirstOrDefault(x => x.Nota.Clave == n.ClaveReferida) is { } referida ? Nombre(referida.Nota) : $"el documento {n.ClaveReferida}";

    private static string Cantidad(RegistroPropuesto r) => $"{r.Cantidad.ToString("#,##0.###", Cultura)} {r.Unidad}";

    private static string Mayuscula(string s) => s.Length == 0 ? s : char.ToUpper(s[0], Cultura) + s[1..];
}
