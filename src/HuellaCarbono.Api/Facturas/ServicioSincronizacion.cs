using HuellaCarbono.Api.Datos;
using Npgsql;

namespace HuellaCarbono.Api.Facturas;

// Cuerpo de POST /entrada/inventario.
public sealed record DocumentoInventario(string? Clave, string? Hash);
public sealed record DatosInventario(List<DocumentoInventario>? Documentos);

public sealed record Diferencia(string Clave, string Estado, long? EntregaId);

// Comparación entre lo que la fuente dice tener (su inventario) y lo que Huella recibió.
public sealed record Sincronizacion(
    DateTime InformadoEn, bool Vigente, string Estado,
    int EnFuente, int AlDia, int Faltan, int Desactualizadas, int Rechazadas, int SoloEnHuella,
    IReadOnlyList<Diferencia> Diferencias, bool DiferenciasTruncadas);

public static class EstadosSincronizacion
{
    public const string Sincronizada = "sincronizada";
    public const string ConDiferencias = "con_diferencias";

    // Estados de cada documento.
    public const string AlDia = "al_dia";
    public const string Falta = "falta";
    public const string Desactualizada = "desactualizada";
    public const string Rechazada = "rechazada";
    public const string SoloEnHuella = "solo_en_huella";
}

// Estado de sincronización entre una fuente externa y Huella. Huella no lee la base del cliente: la fuente
// informa su inventario (clave + hash de cada documento) y aquí se compara. Spec: SPEC-estado-conexiones.md
public static class ServicioSincronizacion
{
    public const int MaximoDocumentos = 20_000;
    public static readonly TimeSpan Vigencia = TimeSpan.FromHours(24);

    // Orden en que se listan las diferencias: primero lo que hay que enviar.
    private static readonly Dictionary<string, int> Prioridad = new()
    {
        [EstadosSincronizacion.Falta] = 0,
        [EstadosSincronizacion.Desactualizada] = 1,
        [EstadosSincronizacion.Rechazada] = 2,
        [EstadosSincronizacion.SoloEnHuella] = 3,
    };

    // Valida y normaliza el inventario. Devuelve el mensaje del primer error, o null si está bien.
    public static (List<(string Clave, string? Hash)> Documentos, string? Error) Validar(DatosInventario? datos)
    {
        const string ayuda = "Envía { \"documentos\": [ { \"clave\": \"76111111-6/33/1001\", \"hash\": \"<sha256>\" } ] }.";
        if (datos?.Documentos is not { } lista) return ([], $"Falta «documentos». {ayuda}");
        if (lista.Count > MaximoDocumentos)
            return ([], $"El inventario trae {lista.Count} documentos; el máximo es {MaximoDocumentos}.");

        var documentos = new List<(string, string?)>(lista.Count);
        var vistas = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < lista.Count; i++)
        {
            var d = lista[i];
            if (NormalizarClave(d?.Clave) is not { } clave)
                return ([], $"Documento {i}: la clave «{d?.Clave}» no es válida. Usa «RUT emisor/tipo/folio», por ejemplo 76111111-6/33/1001.");
            if (!vistas.Add(clave))
                return ([], $"Documento {i}: la clave {clave} está repetida.");
            string? hash = null;
            if (!string.IsNullOrWhiteSpace(d!.Hash))
            {
                hash = d.Hash.Trim().ToLowerInvariant();
                if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit))
                    return ([], $"Documento {i}: «hash» debe ser el SHA-256 del archivo en hexadecimal (64 caracteres).");
            }
            documentos.Add((clave, hash));
        }
        return (documentos, null);
    }

    // "76.111.111-6/33/1001" → "76111111-6/33/1001", igual que la clave que lee LectorDte.
    public static string? NormalizarClave(string? texto)
    {
        var partes = texto?.Trim().Split('/');
        if (partes is not { Length: 3 }) return null;
        var rut = Rut.Normalizar(partes[0]);
        if (rut is null || !int.TryParse(partes[1], out var tipo) || tipo <= 0
            || !long.TryParse(partes[2], out var folio) || folio <= 0) return null;
        return $"{rut}/{tipo}/{folio}";
    }

    // Reemplaza el inventario de la conexión y devuelve la comparación.
    public static async Task<Sincronizacion> GuardarAsync(NpgsqlDataSource ds, long organizacionId, long conexionId,
        List<(string Clave, string? Hash)> documentos, int maximoDiferencias)
    {
        await using (var conn = await ds.OpenConnectionAsync())
        await using (var tx = await conn.BeginTransactionAsync())
        {
            // El upsert bloquea la fila: dos informes simultáneos de la misma conexión no se mezclan.
            await using (var cmd = conn.Comando(tx,
                "insert into inventario_fuente (conexion_id, informado_en, total) values (@c, now(), @n) " +
                "on conflict (conexion_id) do update set informado_en = now(), total = excluded.total",
                ("c", conexionId), ("n", documentos.Count)))
                await cmd.ExecuteNonQueryAsync();
            await using (var cmd = conn.Comando(tx, "delete from inventario_documento where conexion_id = @c", ("c", conexionId)))
                await cmd.ExecuteNonQueryAsync();
            await using (var cmd = conn.Comando(tx,
                "insert into inventario_documento (conexion_id, clave, hash_sha256) " +
                "select @c, clave, hash from unnest(@claves::text[], @hashes::text[]) as t(clave, hash)",
                ("c", conexionId),
                ("claves", documentos.Select(d => d.Clave).ToArray()),
                ("hashes", documentos.Select(d => d.Hash).ToArray())))
                await cmd.ExecuteNonQueryAsync();
            await tx.CommitAsync();
        }
        return (await CompararAsync(ds, organizacionId, conexionId, maximoDiferencias))!;
    }

    // Compara el último inventario de la conexión con lo recibido. null si la fuente nunca informó.
    public static async Task<Sincronizacion?> CompararAsync(NpgsqlDataSource ds, long organizacionId, long conexionId,
        int maximoDiferencias)
    {
        await using var conn = await ds.OpenConnectionAsync();
        DateTime informadoEn;
        await using (var cmd = new NpgsqlCommand("select informado_en from inventario_fuente where conexion_id = @c", conn))
        {
            cmd.Parameters.AddWithValue("c", conexionId);
            if (await cmd.ExecuteScalarAsync() is not DateTime f) return null;
            informadoEn = f;
        }

        // Por documento de la fuente: primero se busca el archivo exacto (hash); si no está, la clave.
        // Solo cuentan entregas de la organización de la conexión.
        const string sql = """
            select i.clave,
                   case when e.id is not null then case when e.estado = 'rechazada' then 'rechazada' else 'al_dia' end
                        when u.entrega_id is null then 'falta'
                        when i.hash_sha256 is null then 'al_dia'
                        else 'desactualizada' end,
                   coalesce(e.id, u.entrega_id)
            from inventario_documento i
            left join entrega e on e.organizacion_id = @o and e.hash_sha256 = i.hash_sha256
            left join lateral (
                select max(d.entrega_id) as entrega_id
                from entrega_documento d join entrega e2 on e2.id = d.entrega_id
                where d.clave = i.clave and e2.organizacion_id = @o) u on true
            where i.conexion_id = @c
            union all
            select d.clave, 'solo_en_huella', max(e.id)
            from entrega_documento d join entrega e on e.id = d.entrega_id
            where e.conexion_id = @c and e.organizacion_id = @o
              and not exists (select 1 from inventario_documento i where i.conexion_id = @c and i.clave = d.clave)
            group by d.clave
            """;
        var filas = new List<Diferencia>();
        await using (var cmd = new NpgsqlCommand(sql, conn))
        {
            cmd.Parameters.AddWithValue("o", organizacionId);
            cmd.Parameters.AddWithValue("c", conexionId);
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                filas.Add(new Diferencia(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetInt64(2)));
        }

        int Contar(string estado) => filas.Count(f => f.Estado == estado);
        var diferencias = filas.Where(f => f.Estado != EstadosSincronizacion.AlDia)
            .OrderBy(f => Prioridad[f.Estado]).ThenBy(f => f.Clave, StringComparer.Ordinal).ToList();
        var (faltan, desactualizadas, rechazadas) = (Contar(EstadosSincronizacion.Falta),
            Contar(EstadosSincronizacion.Desactualizada), Contar(EstadosSincronizacion.Rechazada));

        return new Sincronizacion(
            informadoEn,
            Vigente: DateTime.UtcNow - informadoEn < Vigencia,
            Estado: faltan + desactualizadas + rechazadas == 0 ? EstadosSincronizacion.Sincronizada : EstadosSincronizacion.ConDiferencias,
            EnFuente: filas.Count - Contar(EstadosSincronizacion.SoloEnHuella),
            AlDia: Contar(EstadosSincronizacion.AlDia),
            Faltan: faltan,
            Desactualizadas: desactualizadas,
            Rechazadas: rechazadas,
            SoloEnHuella: Contar(EstadosSincronizacion.SoloEnHuella),
            Diferencias: diferencias.Take(maximoDiferencias).ToList(),
            DiferenciasTruncadas: diferencias.Count > maximoDiferencias);
    }
}
