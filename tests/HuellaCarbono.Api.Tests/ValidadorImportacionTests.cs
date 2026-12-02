using HuellaCarbono.Api.Importacion;
using HuellaCarbono.Motor;

namespace HuellaCarbono.Api.Tests;

public class ValidadorImportacionTests
{
    private const string Cabecera = "instalacion;categoria;fecha_inicio;fecha_fin;cantidad;unidad;documento\n";

    private static readonly ContextoImportacion Contexto = new(
        AnioPeriodo: 2026,
        Instalaciones: [new(10, "Planta Santiago", "CL"), new(11, "Bodega Lima", "PE")],
        Categorias: [new(1, "S1_COMB_MOVIL", "Combustión móvil · Diésel"), new(2, "S2_ELEC", "Electricidad adquirida")],
        Factores:
        [
            new Factor(1, 1, "l", 2.68m, new DateOnly(2025, 1, 1), null, "CL"),
            new Factor(2, 2, "kwh", 0.35m, new DateOnly(2025, 1, 1), null, "CL"),
        ]);

    private static ResultadoValidacion Validar(string filas) => ValidadorImportacion.Validar(Cabecera + filas, Contexto);

    private static ErrorFila UnError(ResultadoValidacion r) => Assert.Single(r.Errores);

    [Fact]
    public void FilaValidaConFormatosChilenos()
    {
        var r = Validar("Planta Santiago;S2_ELEC;01/03/2026;31/03/2026;1.234,5;kWh;FAC-1\n");

        Assert.Empty(r.Errores);
        var f = Assert.Single(r.Validas);
        Assert.Equal(2, f.Fila);
        Assert.Equal(10, f.InstalacionId);
        Assert.Equal(2, f.CategoriaId);
        Assert.Equal(new DateOnly(2026, 3, 1), f.FechaInicio);
        Assert.Equal(new DateOnly(2026, 3, 31), f.FechaFin);
        Assert.Equal(1234.5m, f.Cantidad);
        Assert.Equal("kwh", f.Unidad);
        Assert.Equal("FAC-1", f.Documento);
    }

    [Theory]
    [InlineData("planta santiago;electricidad adquirida;2026-03-01;2026-03-31;1500.75;KWH;")]
    [InlineData("PLANTA SANTIAGO;s2_elec;1-3-2026;31-3-26;1500,75;kwh;")]
    public void AceptaNombresSinDistinguirMayusculasYVariosFormatos(string fila)
    {
        var r = Validar(fila + "\n");

        Assert.Empty(r.Errores);
        Assert.Equal(1500.75m, r.Validas[0].Cantidad);
        Assert.Null(r.Validas[0].Documento);
    }

    [Fact]
    public void AceptaUnidadesConvertiblesYSusNombres()
    {
        var r = Validar("Planta Santiago;S1_COMB_MOVIL;01/03/2026;31/03/2026;20;galones;\n" +
                        "Planta Santiago;S1_COMB_MOVIL;01/04/2026;30/04/2026;20;litros;\n");

        Assert.Empty(r.Errores);
        Assert.Equal(["gal", "l"], r.Validas.Select(v => v.Unidad));
    }

    [Fact]
    public void FaltaUnaColumnaObligatoria()
    {
        var r = ValidadorImportacion.Validar("instalacion;categoria;fecha_inicio;cantidad;unidad\nx;y;z;1;l\n", Contexto);

        var e = UnError(r);
        Assert.Equal(1, e.Fila);
        Assert.Contains("fecha_fin", e.Mensaje);
        Assert.Empty(r.Validas);
    }

    [Theory]
    [InlineData("Planta Inexistente;S2_ELEC;01/03/2026;31/03/2026;10;kwh;", "instalacion", "no existe")]
    [InlineData("Planta Santiago;S9_NADA;01/03/2026;31/03/2026;10;kwh;", "categoria", "no existe")]
    [InlineData("Planta Santiago;S2_ELEC;31/02/2026;31/03/2026;10;kwh;", "fecha_inicio", "fecha")]
    [InlineData("Planta Santiago;S2_ELEC;01/03/2026;28/02/2026;10;kwh;", "fecha_fin", "anterior")]
    [InlineData("Planta Santiago;S2_ELEC;01/03/2025;31/03/2025;10;kwh;", "fecha_inicio", "2026")]
    [InlineData("Planta Santiago;S2_ELEC;01/03/2026;31/03/2026;-5;kwh;", "cantidad", "mayor que cero")]
    [InlineData("Planta Santiago;S2_ELEC;01/03/2026;31/03/2026;diez;kwh;", "cantidad", "número")]
    [InlineData("Planta Santiago;S2_ELEC;01/03/2026;31/03/2026;1.500;kwh;", "cantidad", "ambigu")]
    [InlineData("Planta Santiago;S2_ELEC;01/03/2026;31/03/2026;10;l;", "unidad", "kwh")]
    [InlineData("Bodega Lima;S2_ELEC;01/03/2026;31/03/2026;10;kwh;", "unidad", "región")]
    [InlineData("Planta Santiago;S2_ELEC;01/03/2026;31/03/2026;;kwh;", "cantidad", "obligatori")]
    public void ErroresPorColumna(string fila, string columna, string mensaje)
    {
        var e = UnError(Validar(fila + "\n"));

        Assert.Equal(2, e.Fila);
        Assert.Equal(columna, e.Columna);
        Assert.Contains(mensaje, e.Mensaje, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FacturaRepetidaEnElArchivo()
    {
        var r = Validar("Planta Santiago;S2_ELEC;01/03/2026;31/03/2026;10;kwh;FAC-9\n" +
                        "Planta Santiago;S2_ELEC;01/04/2026;30/04/2026;10;kwh;fac-9\n");

        var e = UnError(r);
        Assert.Equal(3, e.Fila);
        Assert.Equal("documento", e.Columna);
        Assert.Contains("fila 2", e.Mensaje);
    }

    [Fact]
    public void ReportaTodasLasFilasConErrorYNoSoloLaPrimera()
    {
        var r = Validar("Planta Santiago;S2_ELEC;01/03/2026;31/03/2026;10;kwh;\n" +
                        "X;S2_ELEC;01/03/2026;31/03/2026;10;kwh;\n" +
                        "Planta Santiago;S2_ELEC;01/03/2026;31/03/2026;0;kwh;\n");

        Assert.Equal(3, r.Filas);
        Assert.Equal([3, 4], r.Errores.Select(e => e.Fila));
        Assert.Single(r.Validas);
    }

    [Fact]
    public void ArchivoSinFilas()
    {
        var e = UnError(Validar(""));
        Assert.Contains("no tiene filas", e.Mensaje);
    }

    [Fact]
    public void CabecerasConTildesYMayusculas()
    {
        var r = ValidadorImportacion.Validar(
            "Instalación;Categoría;Fecha inicio;Fecha fin;Cantidad;Unidad;Documento\n" +
            "Planta Santiago;S2_ELEC;01/03/2026;31/03/2026;10;kwh;\n", Contexto);

        Assert.Empty(r.Errores);
    }

    [Fact]
    public void LimiteDeFilas()
    {
        var filas = string.Concat(Enumerable.Repeat("Planta Santiago;S2_ELEC;01/03/2026;31/03/2026;10;kwh;\n",
            ValidadorImportacion.MaximoFilas + 1));
        var e = UnError(Validar(filas));
        Assert.Contains(ValidadorImportacion.MaximoFilas.ToString(), e.Mensaje.Replace(".", ""));
    }
}
