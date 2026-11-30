namespace HuellaCarbono.Api.Exportacion;

// Colores de los informes exportados (PDF y Excel). Son los de la app (web/src/estilos.css);
// los textos por alcance son más oscuros que los de la app para leerse bien en letra pequeña.
public static class Paleta
{
    public const string Tinta = "#13201D";
    public const string TintaSuave = "#4A5B56";
    public const string Linea = "#BFCBC4";
    public const string LineaFila = "#DDE4E0";
    public const string FondoEncabezado = "#E6ECE9";
    public const string FondoTotal = "#DBE9E2";
    public const string Alerta = "#9A3524";
    public const string AlertaFondo = "#F3E1DC";
    public const string BandaEtiqueta = "#9FD3BF";
    public const string BandaSecundario = "#C9D4CF";

    // Texto (contraste suficiente sobre blanco y sobre su tinte), tinte de fondo y color sobre la banda oscura.
    public sealed record ColorAlcance(string Texto, string Tinte, string Banda);

    public static readonly IReadOnlyDictionary<string, ColorAlcance> Alcances = new Dictionary<string, ColorAlcance>
    {
        ["1"] = new("#17594A", "#E1EEE9", "#3F9A7F"),
        ["2"] = new("#2B5F8F", "#E3EDF6", "#6FA6D6"),
        ["3"] = new("#7D5512", "#F5ECD9", "#D9A441"),
    };
}
