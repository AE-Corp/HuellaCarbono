using HuellaCarbono.Api.Importacion;

namespace HuellaCarbono.Api.Tests;

public class LectorCsvTests
{
    [Fact]
    public void DetectaPuntoYComaComoLoGuardaExcelEnEspanol()
    {
        var filas = LectorCsv.Leer("a;b;c\n1;2,5;x\n");
        Assert.Equal(["a", "b", "c"], filas[0]);
        Assert.Equal(["1", "2,5", "x"], filas[1]);
    }

    [Fact]
    public void DetectaComa()
    {
        var filas = LectorCsv.Leer("a,b\r\n1,2\r\n");
        Assert.Equal(["1", "2"], filas[1]);
    }

    [Fact]
    public void RespetaComillasConSeparadoresSaltosYComillasDobles()
    {
        var filas = LectorCsv.Leer("nombre;nota\n\"Planta; norte\";\"dijo \"\"hola\"\"\notra línea\"\n");
        Assert.Equal("Planta; norte", filas[1][0]);
        Assert.Equal("dijo \"hola\"\notra línea", filas[1][1]);
    }

    [Fact]
    public void QuitaElBomYOmiteFilasVacias()
    {
        var filas = LectorCsv.Leer("﻿a;b\n\n1;2\n;\n");
        Assert.Equal("a", filas[0][0]);
        Assert.Equal(2, filas.Count(f => f.Any(c => c != "")));
    }

    [Fact]
    public void ConservaElNumeroDeFilaOriginal()
    {
        var filas = LectorCsv.LeerConNumero("a;b\n\n1;2\n");
        Assert.Equal(3, filas.Single(f => f.Celdas[0] == "1").Numero);
    }
}
