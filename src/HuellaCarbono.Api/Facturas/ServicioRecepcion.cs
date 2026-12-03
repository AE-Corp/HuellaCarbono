using System.Security.Cryptography;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using Npgsql;

namespace HuellaCarbono.Api.Facturas;

public sealed record DocumentoEntrega(int Indice, string Clave, int Tipo, long Folio, string Estado);

// Respuesta de POST y GET /entrada/facturas.
public sealed record Entrega(
    long EntregaId, string Estado, bool Repetida, DateTime RecibidaEn, string Archivo,
    IReadOnlyList<DocumentoEntrega> Documentos, IReadOnlyList<ErrorDte> Errores)
{
    // Un reintento recibe el mismo código que el primer envío.
    public int CodigoHttp => Estado == EstadosEntrega.Rechazada ? StatusCodes.Status422UnprocessableEntity : StatusCodes.Status201Created;
}

public static class EstadosEntrega
{
    public const string Recibida = "recibida";
    public const string SinLeer = "sin_leer";
    public const string Rechazada = "rechazada";
}

// Guarda lo que envía una herramienta: deduplica por hash dentro de la organización, conserva el archivo
// original y deja cada DTE leído como documento pendiente. No crea registros. Spec: SPEC-recepcion-facturas.md
public static class ServicioRecepcion
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<Entrega> RecibirAsync(NpgsqlDataSource ds, long organizacionId, long conexionId,
        string archivo, string tipoContenido, byte[] contenido)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(contenido));

        // Camino rápido del reintento: ni siquiera se vuelve a leer el XML.
        var previa = await BuscarPorHashAsync(ds, organizacionId, hash);
        if (previa is not null) return previa;

        var (estado, documentos, errores) = Leer(contenido);

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        (long Id, DateTime RecibidaEn)? insertada = null;
        await using (var cmd = conn.Comando(tx,
            "insert into entrega (organizacion_id, conexion_id, archivo, tipo_contenido, tamano, hash_sha256, contenido, estado, errores) " +
            "values (@o, @c, @a, @t, @n, @h, @b, @e, @err::jsonb) " +
            "on conflict (organizacion_id, hash_sha256) do nothing returning id, recibida_en",
            ("o", organizacionId), ("c", conexionId), ("a", archivo), ("t", tipoContenido), ("n", contenido.Length),
            ("h", hash), ("b", contenido), ("e", estado), ("err", JsonSerializer.Serialize(errores, Json))))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            if (await r.ReadAsync()) insertada = (r.GetInt64(0), r.GetFieldValue<DateTime>(1));
        }
        if (insertada is not { } nueva)
        {
            // Otro envío simultáneo del mismo archivo ganó: se responde con su entrega.
            await tx.RollbackAsync();
            return (await BuscarPorHashAsync(ds, organizacionId, hash))!;
        }
        var (id, recibidaEn) = nueva;

        foreach (var d in documentos)
        {
            await using var cmd = conn.Comando(tx,
                "insert into entrega_documento (entrega_id, indice, clave, rut_emisor, tipo_dte, folio, fecha_emision) " +
                "values (@e, @i, @c, @r, @t, @f, @d)",
                ("e", id), ("i", d.Indice), ("c", d.Clave), ("r", d.Emisor.Rut), ("t", (short)d.Tipo), ("f", d.Folio),
                ("d", d.FechaEmision));
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();

        return new Entrega(id, estado, false, recibidaEn, archivo,
            documentos.Select(d => new DocumentoEntrega(d.Indice, d.Clave, d.Tipo, d.Folio, "pendiente")).ToList(), errores);
    }

    // Entrega de la organización indicada; de otra, null (para el que consulta, no existe).
    public static async Task<Entrega?> ObtenerAsync(NpgsqlDataSource ds, long organizacionId, long id) =>
        await CargarAsync(ds, "id = @v", id, organizacionId, repetida: false);

    private static Task<Entrega?> BuscarPorHashAsync(NpgsqlDataSource ds, long organizacionId, string hash) =>
        CargarAsync(ds, "hash_sha256 = @v", hash, organizacionId, repetida: true);

    private static (string Estado, IReadOnlyList<DocumentoDte> Documentos, IReadOnlyList<ErrorDte> Errores) Leer(byte[] contenido)
    {
        if (contenido.AsSpan().StartsWith("%PDF"u8)) return (EstadosEntrega.SinLeer, [], []);
        var lectura = LectorDte.Leer(contenido);
        return (lectura.Documentos.Count > 0 ? EstadosEntrega.Recibida : EstadosEntrega.Rechazada,
            lectura.Documentos, lectura.Errores);
    }

    private static async Task<Entrega?> CargarAsync(NpgsqlDataSource ds, string condicion, object valor,
        long organizacionId, bool repetida)
    {
        await using var conn = await ds.OpenConnectionAsync();
        long id;
        string estado, archivo, errores;
        DateTime recibidaEn;
        await using (var cmd = new NpgsqlCommand(
            $"select id, estado, recibida_en, archivo, errores::text from entrega where organizacion_id = @o and {condicion}", conn))
        {
            cmd.Parameters.AddWithValue("o", organizacionId);
            cmd.Parameters.AddWithValue("v", valor);
            await using var r = await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return null;
            (id, estado, recibidaEn, archivo, errores) =
                (r.GetInt64(0), r.GetString(1), r.GetFieldValue<DateTime>(2), r.GetString(3), r.GetString(4));
        }

        var documentos = new List<DocumentoEntrega>();
        await using (var cmd = new NpgsqlCommand(
            "select indice, clave, tipo_dte, folio, estado from entrega_documento where entrega_id = @e order by indice", conn))
        {
            cmd.Parameters.AddWithValue("e", id);
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                documentos.Add(new DocumentoEntrega(r.GetInt32(0), r.GetString(1), r.GetInt16(2), r.GetInt64(3), r.GetString(4)));
        }
        return new Entrega(id, estado, repetida, recibidaEn, archivo, documentos,
            JsonSerializer.Deserialize<List<ErrorDte>>(errores, Json)!);
    }
}
