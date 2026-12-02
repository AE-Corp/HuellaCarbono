using System.Text;

namespace HuellaCarbono.Api.Importacion;

// Fila de un archivo de importación (CSV o Excel): su número en el archivo, el que ve la persona, y sus celdas como texto.
public sealed record FilaArchivo(int Numero, string[] Celdas);

// Lector de CSV (RFC 4180) tolerante con lo que guarda Excel: separador ; , o tabulador (se detecta en la
// primera fila), comillas con separadores, saltos de línea y comillas dobles dentro, BOM y CRLF.
public static class LectorCsv
{
    public static List<string[]> Leer(string contenido) => LeerConNumero(contenido).Select(f => f.Celdas).ToList();

    // Filas no vacías con su número en el archivo (1 = cabecera), el mismo que muestra Excel.
    public static List<FilaArchivo> LeerConNumero(string contenido)
    {
        if (contenido.Length > 0 && contenido[0] == '﻿') contenido = contenido[1..];
        var separador = DetectarSeparador(contenido);

        var filas = new List<FilaArchivo>();
        var celdas = new List<string>();
        var celda = new StringBuilder();
        var entreComillas = false;
        var numero = 1;

        void CerrarFila()
        {
            celdas.Add(celda.ToString());
            celda.Clear();
            if (celdas.Any(c => c.Trim().Length > 0)) filas.Add(new FilaArchivo(numero, celdas.ToArray()));
            celdas.Clear();
            numero++;
        }

        for (var i = 0; i < contenido.Length; i++)
        {
            var c = contenido[i];
            if (entreComillas)
            {
                if (c == '"' && i + 1 < contenido.Length && contenido[i + 1] == '"') { celda.Append('"'); i++; }
                else if (c == '"') entreComillas = false;
                else celda.Append(c);
            }
            else if (c == '"') entreComillas = true;
            else if (c == separador) { celdas.Add(celda.ToString()); celda.Clear(); }
            else if (c == '\r') { if (i + 1 < contenido.Length && contenido[i + 1] == '\n') i++; CerrarFila(); }
            else if (c == '\n') CerrarFila();
            else celda.Append(c);
        }
        if (celda.Length > 0 || celdas.Count > 0) CerrarFila();
        return filas;
    }

    // El separador más frecuente fuera de comillas en la primera fila. Excel en español usa punto y coma.
    private static char DetectarSeparador(string contenido)
    {
        int puntoYComa = 0, coma = 0, tab = 0;
        var entreComillas = false;
        foreach (var c in contenido)
        {
            if (c == '"') entreComillas = !entreComillas;
            else if (!entreComillas && c is '\n' or '\r') break;
            else if (!entreComillas && c == ';') puntoYComa++;
            else if (!entreComillas && c == ',') coma++;
            else if (!entreComillas && c == '\t') tab++;
        }
        if (tab > puntoYComa && tab > coma) return '\t';
        return coma > puntoYComa ? ',' : ';';
    }
}
