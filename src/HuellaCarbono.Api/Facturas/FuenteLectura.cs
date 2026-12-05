using System.Net.Sockets;
using System.Text.RegularExpressions;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Facturas;

// Datos de acceso a la base del cliente (la clave, en claro, solo vive en memoria durante la lectura).
public sealed record AccesoFuente(string Host, int Puerto, string BaseDatos, string Usuario, string Clave, string Vista);

// Una fila del inventario de la fuente: los valores originales (para pedir el XML) y la clave normalizada.
public sealed record FilaFuente(string Rut, long Tipo, long Folio, string Clave, string Hash);

// Acceso de solo lectura a la vista que expone el cliente (rut_emisor, tipo_dte, folio, xml, actualizada_en).
// Nunca ejecuta SQL escrito por el admin: el único texto variable es el nombre de la vista, validado y citado.
// Spec: SPEC-conexion-lectura.md
public static partial class FuenteLectura
{
    public const int MaximoFilas = ServicioSincronizacion.MaximoDocumentos;
    public const int SegundosConexion = 10;
    public const int SegundosConsulta = 60;

    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]{0,62}\.)?[A-Za-z_][A-Za-z0-9_]{0,62}$")]
    private static partial Regex NombreVista();

    // "public.huella_facturas" → "\"public\".\"huella_facturas\""; null si no es un identificador simple.
    public static string? CitarVista(string? vista)
    {
        var v = vista?.Trim();
        if (string.IsNullOrEmpty(v) || !NombreVista().IsMatch(v)) return null;
        return string.Join('.', v.Split('.').Select(p => $"\"{p}\""));
    }

    // Abre la conexión y una transacción de solo lectura con tiempo límite por consulta.
    public static async Task<(NpgsqlConnection Conn, NpgsqlTransaction Tx)> AbrirAsync(
        AccesoFuente a, bool permitirReservadas, CancellationToken ct)
    {
        var ip = await RedPermitida.ResolverAsync(a.Host, permitirReservadas, ct);
        var cadena = new NpgsqlConnectionStringBuilder
        {
            Host = ip.ToString(),
            Port = a.Puerto,
            Database = a.BaseDatos,
            Username = a.Usuario,
            Password = a.Clave,
            Timeout = SegundosConexion,
            CommandTimeout = SegundosConsulta + 5,
            // Con redes internas permitidas (desarrollo) la base local suele no tener SSL.
            SslMode = permitirReservadas ? SslMode.Prefer : SslMode.Require,
            Pooling = false,                 // no deja conexiones abiertas a bases de clientes
            ApplicationName = "huella-carbono-lectura",
        }.ConnectionString;

        var conn = new NpgsqlConnection(cadena);
        try
        {
            await Traducir(async () => await conn.OpenAsync(ct));
            var tx = await conn.BeginTransactionAsync(ct);
            await using (var cmd = new NpgsqlCommand(
                $"set transaction read only; set local statement_timeout = {SegundosConsulta * 1000}", conn, tx))
                await cmd.ExecuteNonQueryAsync(ct);
            return (conn, tx);
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }

    // Comprueba la vista (columnas y tipos) y cuenta sus filas.
    public static async Task<long> ProbarAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string vista, CancellationToken ct)
    {
        await Traducir(async () =>
        {
            await using var cmd = new NpgsqlCommand(
                $"select rut_emisor, tipo_dte, folio, xml, actualizada_en from {vista} limit 0", conn, tx);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var tipos = Enumerable.Range(0, r.FieldCount).ToDictionary(r.GetName, r.GetDataTypeName);
            string[] enteros = ["smallint", "integer", "bigint", "numeric"];
            var malas = new List<string>();
            if (tipos["xml"] != "bytea") malas.Add($"xml debe ser bytea (es {tipos["xml"]})");
            if (!enteros.Contains(tipos["tipo_dte"])) malas.Add($"tipo_dte debe ser un número (es {tipos["tipo_dte"]})");
            if (!enteros.Contains(tipos["folio"])) malas.Add($"folio debe ser un número (es {tipos["folio"]})");
            if (!tipos["actualizada_en"].StartsWith("timestamp")) malas.Add($"actualizada_en debe ser una fecha y hora (es {tipos["actualizada_en"]})");
            if (malas.Count > 0)
                throw new ErrorLectura("columnas_invalidas", "La vista tiene columnas con otro tipo: " + string.Join("; ", malas) + ".");
        });
        return await Traducir(async () =>
        {
            await using var cmd = new NpgsqlCommand($"select count(*) from {vista}", conn, tx);
            return (long)(await cmd.ExecuteScalarAsync(ct))!;
        });
    }

    // Inventario completo sin bajar los XML: clave y SHA-256 calculado en la propia fuente. Las filas con clave
    // inválida se cuentan aparte; una clave repetida se toma una sola vez.
    public static async Task<(List<FilaFuente> Filas, int Ignoradas)> InventarioAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, string vista, CancellationToken ct) =>
        await Traducir(async () =>
        {
            await using var cmd = new NpgsqlCommand(
                $"select rut_emisor::text, tipo_dte::bigint, folio::bigint, encode(sha256(xml), 'hex') from {vista} " +
                $"where xml is not null limit {MaximoFilas + 1}", conn, tx);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var filas = new List<FilaFuente>();
            var vistas = new HashSet<string>(StringComparer.Ordinal);
            var ignoradas = 0;
            while (await r.ReadAsync(ct))
            {
                if (filas.Count + ignoradas >= MaximoFilas)
                    throw new ErrorLectura("demasiadas_filas",
                        $"La vista tiene más de {MaximoFilas} facturas. Limítala, por ejemplo a los últimos años.");
                if (r.IsDBNull(0) || r.IsDBNull(1) || r.IsDBNull(2)) { ignoradas++; continue; }
                var (rut, tipo, folio) = (r.GetString(0), r.GetInt64(1), r.GetInt64(2));
                var clave = ServicioSincronizacion.NormalizarClave($"{rut}/{tipo}/{folio}");
                if (clave is null || !vistas.Add(clave)) { ignoradas++; continue; }
                filas.Add(new FilaFuente(rut, tipo, folio, clave, r.GetString(3)));
            }
            return (filas, ignoradas);
        });

    // Trae los XML de las filas indicadas, primero los más recientes. Un XML de más de `maximoBytes` vuelve sin
    // contenido (null) para no cargarlo en memoria.
    public static async Task<List<(FilaFuente Fila, byte[]? Xml)>> TraerAsync(NpgsqlConnection conn, NpgsqlTransaction tx,
        string vista, IReadOnlyList<FilaFuente> filas, int maximo, int maximoBytes, CancellationToken ct) =>
        await Traducir(async () =>
        {
            var porClave = filas.ToDictionary(f => (f.Rut, f.Tipo, f.Folio));
            await using var cmd = new NpgsqlCommand(
                $"select v.rut_emisor::text, v.tipo_dte::bigint, v.folio::bigint, " +
                $"       case when octet_length(v.xml) <= @max then v.xml end " +
                $"from {vista} v join unnest(@r::text[], @t::bigint[], @f::bigint[]) as k(r, t, f) " +
                $"  on v.rut_emisor::text = k.r and v.tipo_dte::bigint = k.t and v.folio::bigint = k.f " +
                $"order by v.actualizada_en desc nulls last limit @limite", conn, tx);
            cmd.Parameters.AddWithValue("max", maximoBytes);
            cmd.Parameters.AddWithValue("r", filas.Select(f => f.Rut).ToArray());
            cmd.Parameters.AddWithValue("t", filas.Select(f => f.Tipo).ToArray());
            cmd.Parameters.AddWithValue("f", filas.Select(f => f.Folio).ToArray());
            cmd.Parameters.AddWithValue("limite", maximo);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var resultado = new List<(FilaFuente, byte[]?)>();
            var vistas = new HashSet<(string, long, long)>();
            while (await r.ReadAsync(ct))
            {
                var k = (r.GetString(0), r.GetInt64(1), r.GetInt64(2));
                if (!vistas.Add(k) || !porClave.TryGetValue(k, out var fila)) continue;
                resultado.Add((fila, r.IsDBNull(3) ? null : r.GetFieldValue<byte[]>(3)));
            }
            return resultado;
        });

    // Convierte los errores de red y de PostgreSQL en ErrorLectura con un mensaje claro y sin datos de acceso.
    private static async Task Traducir(Func<Task> accion) => await Traducir(async () => { await accion(); return 0; });

    private static async Task<T> Traducir<T>(Func<Task<T>> accion)
    {
        try { return await accion(); }
        catch (ErrorLectura) { throw; }
        catch (PostgresException ex)
        {
            throw ex.SqlState switch
            {
                "28P01" or "28000" => new ErrorLectura("credenciales", "El usuario o la contraseña no son correctos."),
                "3D000" => new ErrorLectura("no_conecta", "La base de datos indicada no existe en ese servidor."),
                "42P01" => new ErrorLectura("sin_vista", "No existe la vista en esa base de datos (o el usuario no la ve)."),
                "42703" => new ErrorLectura("columnas_faltantes",
                    "A la vista le faltan columnas: debe tener rut_emisor, tipo_dte, folio, xml y actualizada_en."),
                "42501" => new ErrorLectura("sin_permiso", "El usuario no tiene permiso para leer la vista (falta GRANT SELECT)."),
                "57014" => new ErrorLectura("tiempo_agotado", $"La consulta tardó más de {SegundosConsulta} s."),
                "25006" => new ErrorLectura("solo_lectura", "La vista intentó modificar datos: Huella solo lee."),
                _ => new ErrorLectura("error_fuente", $"La base de datos respondió con un error ({ex.SqlState})."),
            };
        }
        catch (Exception ex) when (ex is NpgsqlException or SocketException or TimeoutException or IOException)
        {
            var tiempo = ex is TimeoutException || ex.InnerException is TimeoutException
                || (ex.InnerException as SocketException)?.SocketErrorCode == SocketError.TimedOut;
            throw tiempo
                ? new ErrorLectura("tiempo_agotado", $"El servidor no respondió en {SegundosConexion} s. Revisa el host, el puerto y que acepte conexiones desde internet.")
                : new ErrorLectura("no_conecta", "No se pudo conectar con el servidor. Revisa el host, el puerto y que acepte conexiones desde internet.");
        }
    }
}
