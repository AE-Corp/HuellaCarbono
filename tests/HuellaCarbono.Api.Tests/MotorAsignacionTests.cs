using HuellaCarbono.Api.Facturas;
using HuellaCarbono.Motor;

namespace HuellaCarbono.Api.Tests;

// SPEC-reglas-asignacion.md: el motor traduce una factura leída a registros propuestos según las reglas.
public class MotorAsignacionTests
{
    private const string Electrica = "76111111-6";
    private const string Estacion = "76444444-2";
    private const int Diesel = 1, Electricidad = 2, Gasolina = 4, GasNatural = 6;
    private static readonly InstalacionAsignable PlantaNorte = new(10, "Planta Norte", "CL");
    private static readonly InstalacionAsignable Bodega = new(11, "Bodega Sur", "CL");

    // Factores de Chile: electricidad en kWh, diésel y gasolina en litros, gas natural en m3.
    private static readonly Factor[] Factores =
    [
        new(1, Electricidad, "kWh", 0.3m, new DateOnly(2020, 1, 1), Region: "CL"),
        new(2, Diesel, "l", 2.7m, new DateOnly(2020, 1, 1)),
        new(3, Gasolina, "l", 2.3m, new DateOnly(2020, 1, 1)),
        new(4, GasNatural, "m3", 2.0m, new DateOnly(2020, 1, 1)),
    ];

    private static ContextoAsignacion Contexto(IEnumerable<ReglaProveedor>? proveedores = null,
        IEnumerable<ReglaInstalacion>? instalaciones = null, IEnumerable<InstalacionAsignable>? sedes = null) =>
        new((proveedores ?? []).ToList(), (instalaciones ?? []).ToList(), (sedes ?? [PlantaNorte, Bodega]).ToList(), Factores);

    private static ReglaProveedor Regla(string rut, int categoria, string item = "", string? unidad = null, long? instalacion = null) =>
        new(0, rut, null, TextoNormalizado.De(item), categoria, unidad, instalacion);

    private static ReglaInstalacion PorCliente(string codigo, long instalacion, string rut = "") =>
        new(0, CamposRegla.CodigoCliente, TextoNormalizado.Codigo(codigo), rut, instalacion);

    private static ItemDte Item(int linea, string nombre, decimal? cantidad, string? unidad, string? descripcion = null) =>
        new(linea, nombre, descripcion, cantidad, unidad, HuellaCarbono.Api.Importacion.Unidades.Normalizar(unidad), null, 1000, []);

    private static DocumentoDte Factura(string rut, params ItemDte[] items) => Factura(rut, "CLI-0045871", true, items);

    private static DocumentoDte Factura(string rut, string? cliente, bool conPeriodo, params ItemDte[] items) =>
        new(0, 33, "Factura electrónica", 1001, new DateOnly(2026, 2, 5), null,
            conPeriodo ? new DateOnly(2026, 1, 1) : null, conPeriodo ? new DateOnly(2026, 1, 31) : null,
            new ParteDte(rut, "Proveedor Demo"), new ParteDte("77222222-K", "Demo SpA", null, cliente, "Camino a Ñipas km 4", "Ránquil"),
            new TotalesDte(null, null, null, 1000), items, []);

    private static readonly ItemDte Energia = Item(1, "Consumo energía activa", 1234.5m, "KWH");
    private static readonly ItemDte CargoFijo = Item(2, "Cargo fijo mensual", 1, "UN");

    [Fact]
    public void FacturaDeElectricidadDaUnRegistroEIgnoraElCargoFijo()
    {
        var r = MotorAsignacion.Asignar(Factura(Electrica, Energia, CargoFijo),
            Contexto([Regla(Electrica, Electricidad, "energía activa")], [PorCliente("CLI-0045871", PlantaNorte.Id)]));

        Assert.Empty(r.Pendientes);
        var registro = Assert.Single(r.Registros);
        // Las listas se comparan aparte: en un record se comparan por referencia.
        var esperado = new RegistroPropuesto(Electricidad, PlantaNorte.Id, 1234.5m, "kwh",
            new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), [], "33-1001 76111111-6", "codigo_cliente");
        Assert.Equal(esperado, registro with { Lineas = esperado.Lineas });
        Assert.Equal([1], registro.Lineas);
        Assert.Equal([new ItemIgnorado(2, "Cargo fijo mensual")], r.Ignorados);
    }

    [Fact]
    public void LaMuestraRealDeElectricidadSeAsignaConLasReglas()
    {
        var lectura = LectorDte.Leer(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Muestras", "dte", "factura-electricidad.xml")));
        var r = MotorAsignacion.Asignar(lectura.Documentos[0],
            Contexto([Regla(Electrica, Electricidad, "ENERGIA ACTIVA")], [PorCliente("cli-0045871", PlantaNorte.Id)]));
        Assert.Equal(1234.5m, Assert.Single(r.Registros).Cantidad);
    }

    [Fact]
    public void UnaFacturaConDieselYGasolinaDaDosRegistros()
    {
        var factura = Factura(Estacion, "TARJ-1", false,
            Item(1, "Petróleo DIÉSEL", 100, "LTS"),
            Item(2, "Gasolina 93", 40, "Litros"),
            Item(3, "Diesel aditivado", 50.5m, "L"));
        var r = MotorAsignacion.Asignar(factura, Contexto(
            [Regla(Estacion, Diesel, "diesel"), Regla(Estacion, Gasolina, "gasolina", instalacion: Bodega.Id)],
            [PorCliente("TARJ-1", PlantaNorte.Id, Estacion)]));

        Assert.Empty(r.Pendientes);
        Assert.Equal(2, r.Registros.Count);
        var diesel = r.Registros.Single(x => x.CategoriaId == Diesel);
        Assert.Equal(150.5m, diesel.Cantidad);                 // dos líneas de diésel, un registro
        Assert.Equal([1, 3], diesel.Lineas);
        Assert.Equal("33-1001 76444444-2 L1", diesel.Documento);
        var gasolina = r.Registros.Single(x => x.CategoriaId == Gasolina);
        Assert.Equal("33-1001 76444444-2 L2", gasolina.Documento);
        // Sin período: la fecha de emisión en ambas fechas.
        Assert.Equal((new DateOnly(2026, 2, 5), new DateOnly(2026, 2, 5)), (gasolina.FechaInicio, gasolina.FechaFin));
        // La regla de instalación por N.º de cliente gana sobre la instalación por defecto de la regla.
        Assert.Equal(PlantaNorte.Id, gasolina.InstalacionId);
    }

    [Fact]
    public void LaReglaMasEspecificaGana()
    {
        var factura = Factura(Estacion, "TARJ-1", false, Item(1, "Gasolina 93", 40, "l"), Item(2, "Lubricante", 2, "l"));
        var r = MotorAsignacion.Asignar(factura, Contexto(
            [Regla(Estacion, Diesel), Regla(Estacion, Gasolina, "gasolina")], sedes: [PlantaNorte]));
        Assert.Equal([(Gasolina, 40m), (Diesel, 2m)], r.Registros.Select(x => (x.CategoriaId, x.Cantidad)));
    }

    [Fact]
    public void OrdenParaElegirLaInstalacion()
    {
        var factura = Factura(Electrica, "CLI-9", true, Item(1, "Energía medidor 99887766", 10, "kwh"));
        ReglaProveedor[] proveedor = [Regla(Electrica, Electricidad, instalacion: Bodega.Id)];
        var porItem = new ReglaInstalacion(0, CamposRegla.Item, "99887766", "", PlantaNorte.Id);
        var porDireccion = new ReglaInstalacion(0, CamposRegla.Direccion, TextoNormalizado.De("ÑIPAS"), "", Bodega.Id);

        string Origen(ContextoAsignacion c) => Assert.Single(MotorAsignacion.Asignar(factura, c).Registros).OrigenInstalacion;
        Assert.Equal("codigo_cliente", Origen(Contexto(proveedor, [PorCliente("cli-9", PlantaNorte.Id), porItem, porDireccion])));
        Assert.Equal("item", Origen(Contexto(proveedor, [porItem, porDireccion])));
        Assert.Equal("direccion", Origen(Contexto(proveedor, [porDireccion])));
        Assert.Equal("defecto", Origen(Contexto(proveedor)));
        Assert.Equal("unica", Origen(Contexto([Regla(Electrica, Electricidad)], sedes: [PlantaNorte])));
    }

    [Fact]
    public void LaReglaDelProveedorGanaALaGenerica()
    {
        var r = MotorAsignacion.Asignar(Factura(Electrica, Energia), Contexto([Regla(Electrica, Electricidad)],
            [PorCliente("CLI-0045871", Bodega.Id), PorCliente("CLI-0045871", PlantaNorte.Id, Electrica)]));
        Assert.Equal(PlantaNorte.Id, Assert.Single(r.Registros).InstalacionId);
    }

    [Fact]
    public void ReglasDelMismoNivelEnConflictoNoSeAdivinan()
    {
        var r = MotorAsignacion.Asignar(Factura(Electrica, "CLI-1", true, Item(1, "Energía planta norte bodega", 5, "kwh")),
            Contexto([Regla(Electrica, Electricidad)], [
                new ReglaInstalacion(0, CamposRegla.Item, "planta norte", "", PlantaNorte.Id),
                new ReglaInstalacion(0, CamposRegla.Item, "bodega", "", Bodega.Id)]));
        Assert.Empty(r.Registros);
        Assert.Equal("instalacion_ambigua", Assert.Single(r.Pendientes).Codigo);
    }

    [Fact]
    public void ProveedorSinReglas()
    {
        var r = MotorAsignacion.Asignar(Factura(Electrica, Energia), Contexto());
        var motivo = Assert.Single(r.Pendientes);
        Assert.Equal("sin_regla_proveedor", motivo.Codigo);
        Assert.Contains("76111111-6", motivo.Mensaje);
    }

    [Fact]
    public void NingunItemCoincide()
    {
        var r = MotorAsignacion.Asignar(Factura(Electrica, CargoFijo), Contexto([Regla(Electrica, Electricidad, "energia")]));
        Assert.Equal("sin_regla_proveedor", Assert.Single(r.Pendientes).Codigo);
        Assert.Single(r.Ignorados);
    }

    [Fact]
    public void SinInstalacionCuandoHayVariasYNingunaRegla()
    {
        var r = MotorAsignacion.Asignar(Factura(Electrica, Energia), Contexto([Regla(Electrica, Electricidad)]));
        var motivo = Assert.Single(r.Pendientes);
        Assert.Equal("sin_instalacion", motivo.Codigo);
        Assert.Contains("CLI-0045871", motivo.Mensaje);
        Assert.Equal(1, motivo.Linea);
    }

    [Theory]
    [InlineData(null, "KWH", "sin_cantidad")]
    [InlineData(0, "KWH", "cantidad_no_positiva")]
    [InlineData(10, null, "unidad_desconocida")]
    [InlineData(10, "UN", "unidad_desconocida")]
    [InlineData(10, "LTS", "unidad_no_aplicable")]   // litros no sirven para electricidad
    public void MotivosPorItem(int? cantidad, string? unidad, string codigo)
    {
        var r = MotorAsignacion.Asignar(Factura(Electrica, Item(1, "Energía", cantidad, unidad)),
            Contexto([Regla(Electrica, Electricidad)], sedes: [PlantaNorte]));
        Assert.Empty(r.Registros);
        Assert.Equal(codigo, Assert.Single(r.Pendientes).Codigo);
    }

    [Fact]
    public void LaUnidadDeLaReglaSoloSeUsaSiElItemNoTraeUnaReconocible()
    {
        ReglaProveedor[] reglas = [Regla(Electrica, Electricidad, unidad: "kwh")];
        var sinUnidad = MotorAsignacion.Asignar(Factura(Electrica, Item(1, "Energía", 10, "UN")), Contexto(reglas, sedes: [PlantaNorte]));
        Assert.Equal("kwh", Assert.Single(sinUnidad.Registros).Unidad);

        // El ítem trae MWh (reconocida): se respeta aunque la regla diga kWh.
        var conUnidad = MotorAsignacion.Asignar(Factura(Electrica, Item(1, "Energía", 2, "MWH")), Contexto(reglas, sedes: [PlantaNorte]));
        Assert.Equal("mwh", Assert.Single(conUnidad.Registros).Unidad);
    }

    [Fact]
    public void TodoONadaPorFactura()
    {
        var r = MotorAsignacion.Asignar(Factura(Estacion, "T", false, Item(1, "Diésel", 100, "l"), Item(2, "Gasolina", null, "l")),
            Contexto([Regla(Estacion, Diesel, "diesel"), Regla(Estacion, Gasolina, "gasolina")], sedes: [PlantaNorte]));
        Assert.Empty(r.Registros);
        var motivo = Assert.Single(r.Pendientes);
        Assert.Equal(("sin_cantidad", 2, "Gasolina"), (motivo.Codigo, motivo.Linea, motivo.Item));
    }

    [Fact]
    public void SinFactoresEnLaRegionDeLaInstalacion()
    {
        var argentina = new InstalacionAsignable(20, "Sede Buenos Aires", "AR");
        var r = MotorAsignacion.Asignar(Factura(Electrica, Energia), Contexto([Regla(Electrica, Electricidad)], sedes: [argentina]));
        var motivo = Assert.Single(r.Pendientes);
        Assert.Equal("unidad_no_aplicable", motivo.Codigo);
        Assert.Contains("región AR", motivo.Mensaje);
    }

    [Fact]
    public void TextoNormalizadoIgnoraTildesMayusculasYEspacios()
    {
        Assert.Equal("diesel b1", TextoNormalizado.De("  DIÉSEL   B1 "));
        Assert.Equal("cli-0045871", TextoNormalizado.Codigo(" CLI - 0045871 "));
        Assert.Equal("", TextoNormalizado.De(null));
    }
}
