using HuellaCarbono.Api.Facturas;
using HuellaCarbono.Motor;

namespace HuellaCarbono.Api.Tests;

// Notas de crédito y débito aplicadas a la factura que corrigen, sin base de datos.
public class AplicacionNotasTests
{
    private const string Rut = "76111111-6";
    private const int Electricidad = 2;
    private static readonly InstalacionAsignable Planta = new(10, "Planta Norte", "CL");

    private static readonly ContextoAsignacion Contexto = new(
        [new ReglaProveedor(1, Rut, null, TextoNormalizado.De("energia activa"), Electricidad, null, Planta.Id)],
        [], [Planta, new InstalacionAsignable(11, "Bodega", "CL")],
        [new Factor(1, Electricidad, "kWh", 0.3m, new DateOnly(2020, 1, 1), Region: "CL")]);

    private static ItemDte Item(decimal? cantidad, string? unidad = "KWH", string nombre = "Consumo energía activa") =>
        new(1, nombre, null, cantidad, unidad, HuellaCarbono.Api.Importacion.Unidades.Normalizar(unidad), null, 1000, []);

    private static DocumentoDte Doc(int tipo, long folio, IReadOnlyList<ItemDte> items, params ReferenciaDte[] referencias) =>
        new(0, tipo, TiposDte.Nombre(tipo), folio, new DateOnly(2026, 2, 5 + (int)(folio % 20)), null,
            new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31),
            new ParteDte(Rut, "Eléctrica"), new ParteDte("77222222-K", "Demo"), new TotalesDte(null, null, null, 1000), items, referencias);

    private static readonly DocumentoDte Factura = Doc(33, 1001, [Item(1000m)]);
    private static readonly RegistroPropuesto Registro = MotorAsignacion.Asignar(Factura, Contexto).Registros.Single();

    private static NotaRecibida Nota(int tipo, long folio, int codRef, ItemDte[] items, int tipoRef = 33, long folioRef = 1001) =>
        new(Doc(tipo, folio, items, new ReferenciaDte(1, tipoRef.ToString(), folioRef.ToString(), null, codRef, null)),
            $"{Rut}/{tipoRef}/{folioRef}", codRef);

    private static ResultadoNotas Aplicar(params NotaRecibida[] notas) =>
        AplicacionNotas.Aplicar(Factura, [Registro], notas, Contexto);

    [Fact]
    public void LaReferenciaEsLaDelDteYNoLaDeUnaOrdenDeCompra()
    {
        var nota = Doc(61, 5, [],
            new ReferenciaDte(1, "801", "OC-77", null, null, "Orden de compra"),
            new ReferenciaDte(2, "33", "0001001", null, 3, "Corrige monto"));
        Assert.Equal(($"{Rut}/33/1001", (int?)3), AplicacionNotas.Referida(nota));
        Assert.Null(AplicacionNotas.Referida(Doc(61, 5, [], new ReferenciaDte(1, "801", "123", null, 1, null))));
        Assert.Null(AplicacionNotas.Referida(Factura));   // una factura no corrige nada
    }

    [Fact]
    public void CreditoRestaYDebitoSuma()
    {
        var r = Aplicar(Nota(61, 5, 3, [Item(200m)]), Nota(56, 6, 3, [Item(50m)]));
        Assert.Equal(850m, Assert.Single(r.Registros).Cantidad);
        Assert.Equal(2, r.Aplicadas);
        Assert.Empty(r.Fallidas);
    }

    [Fact]
    public void UnCreditoPorTodoElConsumoEliminaElRegistro()
    {
        Assert.Empty(Aplicar(Nota(61, 5, 3, [Item(1000m)])).Registros);
    }

    [Fact]
    public void LasNotasSinCantidadOQueSoloCorrigenTextoNoCambianElConsumo()
    {
        var r = Aplicar(Nota(61, 5, 3, [Item(null, null)]), Nota(61, 6, 2, [Item(999m)]),
            Nota(61, 7, 3, [Item(10m, nombre: "Intereses por mora")]));
        Assert.Equal(1000m, Assert.Single(r.Registros).Cantidad);
        Assert.Contains("Solo corrige montos", r.Efectos[$"{Rut}/61/5"]);
        Assert.Contains("Solo corrige texto", r.Efectos[$"{Rut}/61/6"]);
        Assert.Contains("Ningún ítem de la nota coincide", r.Efectos[$"{Rut}/61/7"]);
    }

    [Fact]
    public void UnCreditoQueNoCoincideOQueDejariaNegativoFallaSinTocarLaFactura()
    {
        var r = Aplicar(Nota(61, 5, 3, [Item(10m, "MWH")]), Nota(61, 6, 3, [Item(1500m)]), Nota(61, 7, 3, [Item(100m)]));
        Assert.Equal("nota_sin_coincidencia", r.Fallidas[$"{Rut}/61/5"].Single().Codigo);
        Assert.Equal("ajuste_negativo", r.Fallidas[$"{Rut}/61/6"].Single().Codigo);
        Assert.Equal(900m, Assert.Single(r.Registros).Cantidad);   // solo se aplicó la tercera
    }

    [Fact]
    public void UnDebitoConUnaUnidadNuevaCreaOtroRegistroConElNumeroDeLaNota()
    {
        var r = Aplicar(Nota(56, 9, 3, [Item(1m, "MWH")]));
        Assert.Equal(2, r.Registros.Count);
        var nuevo = r.Registros.Single(x => x.Unidad == "mwh");
        Assert.Equal(($"56-9 {Rut}", Registro.FechaInicio, Registro.FechaFin), (nuevo.Documento, nuevo.FechaInicio, nuevo.FechaFin));
    }

    [Fact]
    public void LaAnulacionSeResuelveEnCadena()
    {
        var anula = Nota(61, 5, 1, [Item(1000m)]);
        var r = Aplicar(anula, Nota(61, 6, 3, [Item(100m)]));
        Assert.Empty(r.Registros);
        Assert.Equal(anula, r.AnuladaPor);

        // Un débito anula ese crédito: la factura vuelve a contar, con el otro crédito aplicado.
        var r2 = Aplicar(anula, Nota(61, 6, 3, [Item(100m)]), Nota(56, 7, 1, [], tipoRef: 61, folioRef: 5));
        Assert.Null(r2.AnuladaPor);
        Assert.Equal(900m, Assert.Single(r2.Registros).Cantidad);
        Assert.Contains("Sin efecto", r2.Efectos[$"{Rut}/61/5"]);
    }
}
