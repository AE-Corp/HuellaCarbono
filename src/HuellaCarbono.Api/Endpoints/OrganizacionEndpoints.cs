using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

public sealed record DatosOrganizacion(string? Nombre);

// El logo viaja como base64 dentro de JSON, igual que los archivos de importación.
public sealed record LogoOrganizacion(string? ContenidoBase64);

public static class OrganizacionEndpoints
{
    public const int TamanoMaximoLogo = 512 * 1024;

    public static void MapOrganizacion(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/organizacion");
        g.MapGet("/logo", ObtenerLogo).RequireAuthorization("Sesion");
        g.MapPut("", Editar).RequireAuthorization("Admin");
        g.MapPut("/logo", GuardarLogo).RequireAuthorization("Admin");
        g.MapDelete("/logo", QuitarLogo).RequireAuthorization("Admin");
    }

    // El tipo se decide por los primeros bytes del archivo, no por lo que diga el navegador.
    // Solo formatos de mapa de bits: un SVG puede llevar scripts.
    public static string? TipoImagen(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            return "image/png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
            return "image/jpeg";
        if (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8))
            return "image/webp";
        return null;
    }

    private static async Task<IResult> ObtenerLogo(ClaimsPrincipal user, NpgsqlDataSource ds, HttpContext http)
    {
        await using var cmd = ds.Comando(
            "select logo, logo_tipo from organizacion where id = @o and logo is not null",
            ("o", user.Usuario().OrganizacionId));
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return Resp.Error(404, "sin_logo", "La organización no tiene logo.");

        // La URL que entrega la sesión cambia con cada logo nuevo (?v=…), así que se puede guardar en caché.
        http.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(r.GetFieldValue<byte[]>(0), r.GetString(1));
    }

    private static async Task<IResult> Editar(DatosOrganizacion d, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        var error = Validaciones.ErrorTexto(d.Nombre, "El nombre de la organización", 2, 120);
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);
        var nombre = d.Nombre!.Trim();

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        string anterior;
        await using (var leer = conn.Comando(tx, "select nombre from organizacion where id = @o for update", ("o", u.OrganizacionId)))
            anterior = (string)(await leer.ExecuteScalarAsync())!;

        if (anterior != nombre)
        {
            await using (var cmd = conn.Comando(tx, "update organizacion set nombre = @n where id = @o",
                ("n", nombre), ("o", u.OrganizacionId)))
                await cmd.ExecuteNonQueryAsync();
            await Db.AuditarAsync(conn, tx, u.Id, "organizacion", u.OrganizacionId, "editar",
                JsonSerializer.Serialize(new { nombre = anterior }), JsonSerializer.Serialize(new { nombre }));
        }
        await tx.CommitAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> GuardarLogo(LogoOrganizacion l, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        if (string.IsNullOrWhiteSpace(l.ContenidoBase64))
            return Resp.Error(400, "datos_invalidos", "Elige una imagen.");
        // Tope previo a decodificar: el base64 ocupa 4/3 del archivo.
        if (l.ContenidoBase64.Length > (TamanoMaximoLogo + 2) / 3 * 4)
            return Resp.Error(400, "logo_grande", "La imagen no puede superar los 512 KB.");

        byte[] bytes;
        try { bytes = Convert.FromBase64String(l.ContenidoBase64); }
        catch (FormatException) { return Resp.Error(400, "datos_invalidos", "La imagen no se pudo leer."); }

        if (bytes.Length > TamanoMaximoLogo)
            return Resp.Error(400, "logo_grande", "La imagen no puede superar los 512 KB.");
        var tipo = TipoImagen(bytes);
        if (tipo is null)
            return Resp.Error(400, "logo_formato", "El logo debe ser una imagen PNG, JPG o WebP.");

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        bool teniaLogo;
        await using (var leer = conn.Comando(tx, "select logo is not null from organizacion where id = @o for update",
            ("o", u.OrganizacionId)))
            teniaLogo = (bool)(await leer.ExecuteScalarAsync())!;
        await using (var cmd = conn.Comando(tx,
            "update organizacion set logo = @l, logo_tipo = @t, logo_actualizado = clock_timestamp() where id = @o",
            ("l", bytes), ("t", tipo), ("o", u.OrganizacionId)))
            await cmd.ExecuteNonQueryAsync();
        // En el historial queda el cambio, no la imagen.
        await Db.AuditarAsync(conn, tx, u.Id, "organizacion", u.OrganizacionId, "editar",
            JsonSerializer.Serialize(new { logo = teniaLogo ? "Con logo" : "Sin logo" }),
            JsonSerializer.Serialize(new { logo = $"Nuevo ({tipo}, {Math.Ceiling(bytes.Length / 1024.0)} KB)" }));
        await tx.CommitAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> QuitarLogo(ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        int cambiadas;
        await using (var cmd = conn.Comando(tx,
            "update organizacion set logo = null, logo_tipo = null, logo_actualizado = null " +
            "where id = @o and logo is not null", ("o", u.OrganizacionId)))
            cambiadas = await cmd.ExecuteNonQueryAsync();
        if (cambiadas > 0)
            await Db.AuditarAsync(conn, tx, u.Id, "organizacion", u.OrganizacionId, "editar",
                JsonSerializer.Serialize(new { logo = "Con logo" }), JsonSerializer.Serialize(new { logo = "Sin logo" }));
        await tx.CommitAsync();
        return Results.NoContent();
    }
}
