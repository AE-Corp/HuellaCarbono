using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Facturas;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

// Datos de acceso de una conexión «lectura». Clave vacía al editar o probar una guardada = se mantiene la guardada.
public sealed record DatosLectura(string? Host, int? Puerto, string? BaseDatos, string? Usuario, string? Clave,
    string? Vista, int? IntervaloMinutos, long? ConexionId = null);

// Lo que se muestra de una conexión «lectura» (nunca la clave).
public sealed record InfoLectura(string Host, int Puerto, string BaseDatos, string Usuario, string Vista, int IntervaloMinutos,
    DateTime? UltimaLecturaEn, DateTime? UltimoIntentoEn, string? UltimoResultado, string? UltimoError, DateTime SiguienteLecturaEn);

// Conexiones en las que Huella lee la base del cliente. Spec: SPEC-conexion-lectura.md
public static class LecturaEndpoints
{
    public const int IntervaloPorDefecto = 60;
    public const int IntervaloMinimo = 15;
    public const int IntervaloMaximo = 1440;

    // Bajo /api/v1/conexiones (política Admin).
    public static void MapLectura(this RouteGroupBuilder conexiones)
    {
        conexiones.MapPost("/probar-lectura", Probar);
        conexiones.MapPut("/{id:long}/lectura", Editar);
    }

    // Valida los datos; con `guardado`, lo que falte se toma de ahí (editar o probar una conexión existente).
    public static (AccesoFuente? Acceso, int Intervalo, string? Error) Validar(DatosLectura? d, AccesoFuente? guardado = null,
        int? intervaloGuardado = null)
    {
        if (d is null) return (null, 0, "Faltan los datos de acceso a la base de datos.");
        static string? Texto(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

        var host = Texto(d.Host) ?? guardado?.Host;
        if (host is null || host.Length > 255 || host.Any(char.IsWhiteSpace))
            return (null, 0, "Indica el servidor (host) sin espacios, por ejemplo db.miempresa.cl.");
        var puerto = d.Puerto ?? guardado?.Puerto ?? 5432;
        if (puerto is < 1 or > 65535) return (null, 0, "El puerto debe estar entre 1 y 65535.");
        var baseDatos = Texto(d.BaseDatos) ?? guardado?.BaseDatos;
        if (baseDatos is null || baseDatos.Length > 63) return (null, 0, "Indica el nombre de la base de datos.");
        var usuario = Texto(d.Usuario) ?? guardado?.Usuario;
        if (usuario is null || usuario.Length > 63) return (null, 0, "Indica el usuario de solo lectura.");
        var clave = string.IsNullOrEmpty(d.Clave) ? guardado?.Clave : d.Clave;
        if (clave is null || clave.Length > 200) return (null, 0, "Indica la contraseña del usuario.");
        var vista = Texto(d.Vista) ?? guardado?.Vista ?? "huella_facturas";
        if (FuenteLectura.CitarVista(vista) is null)
            return (null, 0, "El nombre de la vista debe ser «nombre» o «esquema.nombre» (letras, números y _).");
        var intervalo = d.IntervaloMinutos ?? intervaloGuardado ?? IntervaloPorDefecto;
        if (intervalo is < IntervaloMinimo or > IntervaloMaximo)
            return (null, 0, $"El intervalo debe estar entre {IntervaloMinimo} y {IntervaloMaximo} minutos.");
        return (new AccesoFuente(host, puerto, baseDatos, usuario, clave, vista), intervalo, null);
    }

    public static IResult ErrorDe(ErrorLectura e) => Resp.Error(400, e.Codigo, e.Message);

    // Prueba sin guardar. 200 con { ok, documentos } o { ok: false, error: { codigo, mensaje } }.
    private static async Task<IResult> Probar(DatosLectura d, ClaimsPrincipal user, NpgsqlDataSource ds,
        ServicioLectura lectura, CancellationToken ct)
    {
        AccesoFuente? guardado = null;
        if (d.ConexionId is { } id)
        {
            var leido = await LeerGuardadoAsync(ds, id, user.Usuario().OrganizacionId);
            if (leido is null) return Resp.Error(404, "no_existe", "La conexión no existe.");
            try { guardado = leido.Value.Acceso with { Clave = lectura.Descifrar(leido.Value.Acceso.Clave) }; }
            catch (ErrorLectura e) { if (string.IsNullOrEmpty(d.Clave)) return Results.Ok(Fallo(e)); guardado = leido.Value.Acceso; }
        }
        var (acceso, _, error) = Validar(d, guardado);
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);
        try
        {
            var documentos = await lectura.ProbarAsync(acceso!, ct);
            return Results.Ok(new { ok = true, documentos, error = (object?)null });
        }
        catch (ErrorLectura e) { return Results.Ok(Fallo(e)); }
    }

    private static object Fallo(ErrorLectura e) =>
        new { ok = false, documentos = (long?)null, error = new { codigo = e.Codigo, mensaje = e.Message } };

    // Edita el acceso. Se prueba antes de guardar; la clave vacía mantiene la guardada.
    private static async Task<IResult> Editar(long id, DatosLectura d, ClaimsPrincipal user, NpgsqlDataSource ds,
        ServicioLectura lectura, CancellationToken ct)
    {
        var u = user.Usuario();
        var leido = await LeerGuardadoAsync(ds, id, u.OrganizacionId);
        if (leido is null) return Resp.Error(404, "no_existe", "La conexión no existe.");
        var (antes, intervaloAntes, activa) = leido.Value;
        if (!activa) return Resp.Error(409, "conexion_revocada", "La conexión está revocada: crea una nueva.");

        var cambiaClave = !string.IsNullOrEmpty(d.Clave);
        AccesoFuente guardado;
        try { guardado = antes with { Clave = lectura.Descifrar(antes.Clave) }; }
        catch (ErrorLectura) when (cambiaClave) { guardado = antes; }
        catch (ErrorLectura e) { return ErrorDe(e); }

        var (acceso, intervalo, error) = Validar(d, guardado, intervaloAntes);
        if (error is not null) return Resp.Error(400, "datos_invalidos", error);
        try { await lectura.ProbarAsync(acceso!, ct); }
        catch (ErrorLectura e) { return ErrorDe(e); }

        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var cmd = conn.Comando(tx,
            "update conexion_lectura set host = @h, puerto = @p, base_datos = @b, usuario = @u, clave_cifrada = @c, vista = @v, " +
            "intervalo_minutos = @i, ultimo_error = null, siguiente_lectura_en = now() where conexion_id = @id",
            ("h", acceso!.Host), ("p", acceso.Puerto), ("b", acceso.BaseDatos), ("u", acceso.Usuario),
            ("c", lectura.Cifrar(acceso.Clave)), ("v", acceso.Vista), ("i", intervalo), ("id", id)))
            await cmd.ExecuteNonQueryAsync(ct);
        await Db.AuditarAsync(conn, tx, u.Id, "conexion", id, "editar",
            JsonSerializer.Serialize(Auditable(antes, intervaloAntes)),
            JsonSerializer.Serialize(new Dictionary<string, object>(Auditable(acceso, intervalo)) { ["claveCambiada"] = cambiaClave }));
        await tx.CommitAsync(ct);
        lectura.Despertar();   // lee con los datos nuevos de inmediato
        return Results.Ok(new { id });
    }

    // Lo que va al historial: todo menos la clave.
    public static Dictionary<string, object> Auditable(AccesoFuente a, int intervalo) => new()
    {
        ["host"] = a.Host, ["puerto"] = a.Puerto, ["baseDatos"] = a.BaseDatos, ["usuario"] = a.Usuario,
        ["vista"] = a.Vista, ["intervaloMinutos"] = intervalo,
    };

    private static async Task<(AccesoFuente Acceso, int Intervalo, bool Activa)?> LeerGuardadoAsync(
        NpgsqlDataSource ds, long id, long org)
    {
        await using var cmd = ds.Comando(
            "select l.host, l.puerto, l.base_datos, l.usuario, l.clave_cifrada, l.vista, l.intervalo_minutos, c.activa " +
            "from conexion c join conexion_lectura l on l.conexion_id = c.id where c.id = @id and c.organizacion_id = @o",
            ("id", id), ("o", org));
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return null;
        return (new AccesoFuente(r.GetString(0), r.GetInt32(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5)),
            r.GetInt32(6), r.GetBoolean(7));
    }

    // Estado de lectura de las conexiones de la organización (para la tabla y el panel).
    public static async Task<Dictionary<long, InfoLectura>> InfoAsync(NpgsqlDataSource ds, long org, long? conexionId = null)
    {
        await using var cmd = ds.Comando(
            "select l.conexion_id, l.host, l.puerto, l.base_datos, l.usuario, l.vista, l.intervalo_minutos, l.ultima_lectura_en, " +
            "l.ultimo_intento_en, l.ultimo_resultado, l.ultimo_error, l.siguiente_lectura_en " +
            "from conexion_lectura l join conexion c on c.id = l.conexion_id " +
            "where c.organizacion_id = @o and (@c::bigint is null or c.id = @c)", ("o", org), ("c", conexionId));
        await using var r = await cmd.ExecuteReaderAsync();
        var info = new Dictionary<long, InfoLectura>();
        while (await r.ReadAsync())
        {
            DateTime? Fecha(int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateTime>(i);
            string? Texto(int i) => r.IsDBNull(i) ? null : r.GetString(i);
            info[r.GetInt64(0)] = new InfoLectura(r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetString(4), r.GetString(5),
                r.GetInt32(6), Fecha(7), Fecha(8), Texto(9), Texto(10), r.GetFieldValue<DateTime>(11));
        }
        return info;
    }
}
