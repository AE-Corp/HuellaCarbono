using HuellaCarbono.Motor;

namespace HuellaCarbono.Api.Facturas;

// Reglas de la organización, ya normalizadas (RUT 12345678-K; textos con TextoNormalizado).
public sealed record ReglaProveedor(long Id, string RutEmisor, string? Nombre, string ItemContiene, int CategoriaId,
    string? Unidad, long? InstalacionId);

public static class CamposRegla
{
    public const string CodigoCliente = "codigo_cliente";
    public const string Direccion = "direccion";
    public const string Item = "item";
    public static readonly string[] Todos = [CodigoCliente, Direccion, Item];
}

// RutEmisor "" = vale para cualquier proveedor.
public sealed record ReglaInstalacion(long Id, string Campo, string Valor, string RutEmisor, long InstalacionId);

public sealed record InstalacionAsignable(long Id, string Nombre, string? Region);

public sealed record ContextoAsignacion(
    IReadOnlyList<ReglaProveedor> ReglasProveedor,
    IReadOnlyList<ReglaInstalacion> ReglasInstalacion,
    IReadOnlyList<InstalacionAsignable> Instalaciones,
    IReadOnlyList<Factor> Factores);

// Registros vacío si hay algún pendiente: una factura se registra completa o no se registra.
public sealed record ResultadoAsignacion(
    IReadOnlyList<RegistroPropuesto> Registros,
    IReadOnlyList<MotivoPendiente> Pendientes,
    IReadOnlyList<ItemIgnorado> Ignorados);

// OrigenInstalacion: codigo_cliente, item, direccion, defecto (de la regla de proveedor) o unica.
public sealed record RegistroPropuesto(int CategoriaId, long InstalacionId, decimal Cantidad, string Unidad,
    DateOnly FechaInicio, DateOnly FechaFin, IReadOnlyList<int> Lineas, string Documento, string OrigenInstalacion);

public sealed record MotivoPendiente(string Codigo, string Mensaje, int? Linea = null, string? Item = null);

public sealed record ItemIgnorado(int Linea, string Nombre);

// Traduce una factura leída por LectorDte a registros de actividad propuestos, según las reglas del
// administrador. Puro: sin base de datos ni efectos. Nunca adivina: ante una regla faltante o un conflicto
// devuelve el motivo. Spec: SPEC-reglas-asignacion.md
public static class MotorAsignacion
{
    public static ResultadoAsignacion Asignar(DocumentoDte documento, ContextoAsignacion contexto)
    {
        var delEmisor = contexto.ReglasProveedor.Where(r => r.RutEmisor == documento.Emisor.Rut).ToList();
        if (delEmisor.Count == 0)
            return Pendiente(new MotivoPendiente("sin_regla_proveedor",
                $"No hay reglas para el proveedor {documento.Emisor.RazonSocial ?? documento.Emisor.Rut} (RUT {documento.Emisor.Rut})."));

        var pendientes = new List<MotivoPendiente>();
        var ignorados = new List<ItemIgnorado>();
        var asignados = new List<(ItemDte Item, int Categoria, long Instalacion, string Unidad, string Origen)>();

        // Período facturado si viene (servicios); si no, la fecha de emisión (combustible).
        var inicio = documento.PeriodoDesde ?? documento.FechaEmision;
        var fin = documento.PeriodoHasta ?? (documento.PeriodoDesde is null ? documento.FechaEmision : inicio);
        if (fin < inicio) fin = inicio;

        foreach (var item in documento.Items)
        {
            var regla = ReglaDelItem(item, delEmisor);
            if (regla is null)
            {
                ignorados.Add(new ItemIgnorado(item.Linea, item.Nombre));
                continue;
            }
            void Falta(string codigo, string mensaje) => pendientes.Add(new MotivoPendiente(codigo, mensaje, item.Linea, item.Nombre));

            if (item.Cantidad is not { } cantidad)
            {
                Falta("sin_cantidad", $"El ítem «{item.Nombre}» no informa la cantidad consumida.");
                continue;
            }
            if (cantidad <= 0)
            {
                Falta("cantidad_no_positiva", $"El ítem «{item.Nombre}» tiene cantidad {cantidad}: debe ser mayor que cero.");
                continue;
            }
            var unidad = item.Unidad ?? regla.Unidad;
            if (unidad is null)
            {
                Falta("unidad_desconocida", item.UnidadOriginal is null
                    ? $"El ítem «{item.Nombre}» no informa la unidad. Indica la unidad en la regla del proveedor."
                    : $"La unidad «{item.UnidadOriginal}» del ítem «{item.Nombre}» no se reconoce. Indica la unidad en la regla del proveedor.");
                continue;
            }

            var (instalacionId, origen, error) = Instalacion(documento, item, regla, contexto);
            if (error is not null)
            {
                pendientes.Add(error with { Linea = item.Linea, Item = item.Nombre });
                continue;
            }
            var instalacion = contexto.Instalaciones.First(i => i.Id == instalacionId);
            var aplicables = MotorCalculo.UnidadesAplicables(contexto.Factores, regla.CategoriaId, inicio, instalacion.Region);
            if (!aplicables.Unidades.Contains(unidad))
            {
                Falta("unidad_no_aplicable", aplicables.Unidades.Count == 0
                    ? $"No hay factores de emisión para la categoría del ítem «{item.Nombre}» en la región {instalacion.Region} a la fecha {inicio:dd/MM/yyyy}."
                    : $"La unidad «{unidad}» no sirve para la categoría del ítem «{item.Nombre}». Unidades posibles: {string.Join(", ", aplicables.Unidades)}.");
                continue;
            }
            asignados.Add((item, regla.CategoriaId, instalacionId!.Value, unidad, origen!));
        }

        if (asignados.Count == 0 && pendientes.Count == 0)
            pendientes.Add(new MotivoPendiente("sin_regla_proveedor",
                $"Ningún ítem de la factura coincide con las reglas del proveedor {documento.Emisor.RazonSocial ?? documento.Emisor.Rut}."));
        if (pendientes.Count > 0) return new ResultadoAsignacion([], pendientes, ignorados);

        // Un registro por categoría, instalación y unidad: dos líneas de diésel se suman.
        var grupos = asignados
            .GroupBy(a => (a.Categoria, a.Instalacion, a.Unidad))
            .OrderBy(g => g.Min(a => a.Item.Linea))
            .ToList();
        var documentoBase = $"{documento.Tipo}-{documento.Folio} {documento.Emisor.Rut}";
        var registros = grupos.Select(g =>
        {
            var lineas = g.Select(a => a.Item.Linea).Order().ToList();
            // El N.º de documento no se repite en la organización: con varios registros, cada uno lleva su primera línea.
            var doc = grupos.Count == 1 ? documentoBase : $"{documentoBase} L{lineas[0]}";
            return new RegistroPropuesto(g.Key.Categoria, g.Key.Instalacion, g.Sum(a => a.Item.Cantidad!.Value), g.Key.Unidad,
                inicio, fin, lineas, doc, g.First().Origen);
        }).ToList();
        return new ResultadoAsignacion(registros, [], ignorados);
    }

    private static ResultadoAsignacion Pendiente(MotivoPendiente motivo) => new([], [motivo], []);

    // La regla más específica gana: «diesel» antes que la regla vacía del mismo proveedor.
    private static ReglaProveedor? ReglaDelItem(ItemDte item, IEnumerable<ReglaProveedor> delEmisor)
    {
        var texto = TextoNormalizado.De($"{item.Nombre} {item.Descripcion}");
        return delEmisor
            .Where(r => r.ItemContiene.Length == 0 || texto.Contains(r.ItemContiene, StringComparison.Ordinal))
            .OrderByDescending(r => r.ItemContiene.Length)
            .FirstOrDefault();
    }

    // N.º de cliente → texto en el ítem → texto en la dirección → instalación por defecto → instalación única.
    // En cada nivel, las reglas del mismo proveedor antes que las genéricas.
    private static (long? Id, string? Origen, MotivoPendiente? Error) Instalacion(
        DocumentoDte documento, ItemDte item, ReglaProveedor regla, ContextoAsignacion contexto)
    {
        var codigo = TextoNormalizado.Codigo(documento.Receptor.CodigoInterno);
        var textoItem = TextoNormalizado.De($"{item.Nombre} {item.Descripcion}");
        var direccion = TextoNormalizado.De(documento.Receptor.Direccion);

        var niveles = new (string Campo, Func<ReglaInstalacion, bool> Coincide)[]
        {
            (CamposRegla.CodigoCliente, r => codigo.Length > 0 && r.Valor == codigo),
            (CamposRegla.Item, r => textoItem.Contains(r.Valor, StringComparison.Ordinal)),
            (CamposRegla.Direccion, r => direccion.Contains(r.Valor, StringComparison.Ordinal)),
        };
        foreach (var (campo, coincide) in niveles)
        {
            var candidatas = contexto.ReglasInstalacion
                .Where(r => r.Campo == campo && (r.RutEmisor == documento.Emisor.Rut || r.RutEmisor == "") && coincide(r))
                .ToList();
            if (candidatas.Count == 0) continue;
            var delProveedor = candidatas.Where(r => r.RutEmisor != "").ToList();
            var elegidas = (delProveedor.Count > 0 ? delProveedor : candidatas).Select(r => r.InstalacionId).Distinct().ToList();
            if (elegidas.Count > 1)
            {
                var nombres = elegidas.Select(id => contexto.Instalaciones.FirstOrDefault(i => i.Id == id)?.Nombre ?? $"N.º {id}");
                return (null, null, new MotivoPendiente("instalacion_ambigua",
                    $"Varias reglas de instalación coinciden y apuntan a instalaciones distintas ({string.Join(", ", nombres)}). Deja solo una."));
            }
            if (contexto.Instalaciones.Any(i => i.Id == elegidas[0])) return (elegidas[0], campo, null);
        }

        if (regla.InstalacionId is { } defecto && contexto.Instalaciones.Any(i => i.Id == defecto))
            return (defecto, "defecto", null);
        if (contexto.Instalaciones.Count == 1)
            return (contexto.Instalaciones[0].Id, "unica", null);

        return (null, null, new MotivoPendiente("sin_instalacion", string.IsNullOrEmpty(documento.Receptor.CodigoInterno)
            ? "No se pudo saber a qué instalación corresponde. Crea una regla de instalación o indica una instalación por defecto en la regla del proveedor."
            : $"No hay una regla de instalación para el N.º de cliente «{documento.Receptor.CodigoInterno}»."));
    }
}
