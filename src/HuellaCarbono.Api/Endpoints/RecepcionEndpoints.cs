using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Facturas;
using HuellaCarbono.Api.Seguridad;
using Microsoft.Net.Http.Headers;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

// Recepción de facturas desde herramientas conectadas (solo con llave, bajo /entrada).
// Spec: SPEC-recepcion-facturas.md
public static class RecepcionEndpoints
{
    public const int TamanoMaximo = LectorDte.TamanoMaximo;
    private const int Holgura = 64 * 1024;                               // cabeceras multipart y campos JSON
    private const int MaximoCuerpoJson = (TamanoMaximo + 2) / 3 * 4 + Holgura;   // el base64 ocupa 4/3

    private static readonly HashSet<string> TiposCrudos =
        ["application/xml", "text/xml", "application/pdf", "application/octet-stream"];

    public static void MapRecepcion(this RouteGroupBuilder entrada)
    {
        entrada.MapPost("/facturas", Recibir);
        entrada.MapGet("/facturas/{id:long}", Obtener);
    }

    private sealed record Archivo(string Nombre, byte[] Contenido);

    private static async Task<IResult> Recibir(HttpRequest req, ClaimsPrincipal user, NpgsqlDataSource ds,
        ServicioProcesamiento procesamiento)
    {
        if (!MediaTypeHeaderValue.TryParse(req.ContentType, out var tipo) || tipo.MediaType.Value is not { } media)
            return NoSoportado();
        media = media.ToLowerInvariant();

        Archivo? archivo;
        IResult? error;
        if (TiposCrudos.Contains(media))
        {
            var (cuerpo, err) = await LeerCuerpoAsync(req, TamanoMaximo);
            (archivo, error) = (cuerpo is null ? null : new Archivo(NombreCrudo(req), cuerpo), err);
        }
        else if (media == "multipart/form-data")
            (archivo, error) = await LeerMultipartAsync(req);
        else if (media == "application/json")
            (archivo, error) = await LeerJsonAsync(req);
        else
            return NoSoportado();

        if (error is not null) return error;
        if (archivo!.Contenido.Length == 0)
            return Resp.Error(400, "archivo_vacio", "El archivo está vacío.");
        if (archivo.Contenido.Length > TamanoMaximo)
            return Grande();

        var u = user.Usuario();
        var conexionId = long.Parse(user.FindFirstValue(AutenticacionConexion.ClaimConexion)!);
        var entrega = await ServicioRecepcion.RecibirAsync(ds, u.OrganizacionId, conexionId,
            Limpiar(archivo.Nombre), media, archivo.Contenido);
        if (!entrega.Repetida && entrega.Documentos.Count > 0) procesamiento.Despertar();   // se registra en segundo plano
        return Results.Json(entrega, statusCode: entrega.CodigoHttp);
    }

    private static async Task<IResult> Obtener(long id, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var entrega = await ServicioRecepcion.ObtenerAsync(ds, user.Usuario().OrganizacionId, id);
        return entrega is null ? Resp.Error(404, "no_existe", "La entrega no existe.") : Results.Ok(entrega);
    }

    // Lee el cuerpo completo sin pasar del tope: así un envío enorme no llega a ocupar memoria.
    internal static async Task<(byte[]? Cuerpo, IResult? Error)> LeerCuerpoAsync(HttpRequest req, int maximo)
    {
        if (req.ContentLength > maximo) return (null, Grande());
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int leidos;
        while ((leidos = await req.Body.ReadAsync(buffer)) > 0)
        {
            if (ms.Length + leidos > maximo) return (null, Grande());
            ms.Write(buffer, 0, leidos);
        }
        return (ms.ToArray(), null);
    }

    private static async Task<(Archivo?, IResult?)> LeerMultipartAsync(HttpRequest req)
    {
        var (cuerpo, error) = await LeerCuerpoAsync(req, TamanoMaximo + Holgura);
        if (error is not null) return (null, error);
        req.Body = new MemoryStream(cuerpo!, writable: false);
        IFormCollection form;
        try { form = await req.ReadFormAsync(); }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            return (null, Resp.Error(400, "formato_invalido", "El formulario multipart está mal formado."));
        }
        var f = form.Files.FirstOrDefault();
        if (f is null)
            return (null, Resp.Error(400, "falta_archivo", "El formulario no trae ningún campo de tipo archivo."));
        using var ms = new MemoryStream();
        await f.CopyToAsync(ms);
        return (new Archivo(f.FileName, ms.ToArray()), null);
    }

    private static async Task<(Archivo?, IResult?)> LeerJsonAsync(HttpRequest req)
    {
        var (cuerpo, error) = await LeerCuerpoAsync(req, MaximoCuerpoJson);
        if (error is not null) return (null, error);
        const string ayuda = "Envía { \"archivo\": \"factura.xml\", \"contenidoBase64\": \"…\" }.";
        try
        {
            using var doc = JsonDocument.Parse(cuerpo);
            var raiz = doc.RootElement;
            if (raiz.ValueKind != JsonValueKind.Object
                || !raiz.TryGetProperty("contenidoBase64", out var c) || c.ValueKind != JsonValueKind.String)
                return (null, Resp.Error(400, "formato_invalido", $"Falta «contenidoBase64». {ayuda}"));
            var nombre = raiz.TryGetProperty("archivo", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
            return (new Archivo(nombre ?? "", Convert.FromBase64String(c.GetString()!)), null);
        }
        catch (JsonException)
        {
            return (null, Resp.Error(400, "formato_invalido", $"El cuerpo no es un JSON válido. {ayuda}"));
        }
        catch (FormatException)
        {
            return (null, Resp.Error(400, "formato_invalido", "«contenidoBase64» no es base64 válido."));
        }
    }

    private static string NombreCrudo(HttpRequest req) =>
        req.Headers["X-Archivo"].FirstOrDefault() is { Length: > 0 } cabecera ? cabecera : req.Query["archivo"].FirstOrDefault() ?? "";

    // Solo el nombre final (sin carpetas) y de largo razonable.
    private static string Limpiar(string nombre)
    {
        var limpio = Path.GetFileName(nombre.Replace('\\', '/')).Trim();
        if (limpio.Length > 200) limpio = limpio[..200];
        return limpio.Length == 0 ? "sin-nombre" : limpio;
    }

    private static IResult Grande() =>
        Resp.Error(413, "archivo_grande", "El archivo supera los 2 MB. Envía los documentos en varios archivos.");

    private static IResult NoSoportado() =>
        Resp.Error(415, "formato_no_soportado",
            "Envía el archivo como application/xml, application/pdf, multipart/form-data o application/json (con contenidoBase64).");
}
