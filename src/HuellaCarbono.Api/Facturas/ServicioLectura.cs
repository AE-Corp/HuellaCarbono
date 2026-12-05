using System.Security.Cryptography;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;

namespace HuellaCarbono.Api.Facturas;

public sealed record ResultadoLectura(bool Ok, string Mensaje);

// Conexiones de tipo «lectura»: Huella lee la vista del cliente, arma el inventario, trae lo que falta o cambió y
// lo recibe por el mismo camino que POST /entrada/facturas. Spec: SPEC-conexion-lectura.md
public sealed class ServicioLectura(NpgsqlDataSource ds, IDataProtectionProvider proteccion, IConfiguration config,
    IHostEnvironment entorno, ServicioProcesamiento procesamiento, ILogger<ServicioLectura> log)
{
    private readonly IDataProtector _protector = proteccion.CreateProtector("conexion-lectura");
    private readonly SemaphoreSlim _despertar = new(0, 1);

    // En desarrollo y pruebas la fuente suele estar en localhost; en producción solo direcciones públicas.
    public bool PermitirRedesPrivadas =>
        config.GetValue<bool?>("Lectura:PermitirRedesPrivadas") ?? (entorno.IsDevelopment() || entorno.IsEnvironment("Testing"));
    public int MaximoPorLectura => config.GetValue("Lectura:MaximoPorLectura", 500);
    public int LecturasSimultaneas => config.GetValue("Lectura:Simultaneas", 3);

    public string Cifrar(string clave) => _protector.Protect(clave);

    public string Descifrar(string cifrada)
    {
        try { return _protector.Unprotect(cifrada); }
        catch (CryptographicException)
        {
            // Pasa si se perdieron las llaves de Data Protection (por ejemplo, un contenedor nuevo sin llaves persistidas).
            throw new ErrorLectura("credenciales_ilegibles",
                "No se pudo descifrar la contraseña guardada. Vuelve a ingresarla en «Editar acceso».");
        }
    }

    // Avisa al lector en segundo plano que hay trabajo (botón «Sincronizar» o conexión nueva).
    public void Despertar()
    {
        try { _despertar.Release(); } catch (SemaphoreFullException) { }   // ya estaba avisado
    }

    public async Task EsperarAsync(TimeSpan maximo, CancellationToken ct)
    {
        try { await _despertar.WaitAsync(maximo, ct); } catch (OperationCanceledException) { }
    }

    public async Task<long> ProbarAsync(AccesoFuente acceso, CancellationToken ct)
    {
        var vista = FuenteLectura.CitarVista(acceso.Vista)
            ?? throw new ErrorLectura("vista_invalida", "El nombre de la vista debe ser «nombre» o «esquema.nombre» (letras, números y _).");
        var (conn, tx) = await FuenteLectura.AbrirAsync(acceso, PermitirRedesPrivadas, ct);
        await using (conn)
        await using (tx)
            return await FuenteLectura.ProbarAsync(conn, tx, vista, ct);
    }

    // Toma hasta N conexiones que deben leerse (por horario o por una solicitud pendiente) y las lee.
    // Sirve con varias instancias de la API: cada una toma filas distintas (skip locked).
    public async Task<int> ProcesarPendientesAsync(CancellationToken ct)
    {
        var tomadas = new List<long>();
        var solicitudes = new Dictionary<long, long>();
        await using (var conn = await ds.OpenConnectionAsync(ct))
        await using (var tx = await conn.BeginTransactionAsync(ct))
        {
            // Se corre la próxima lectura 10 min mientras se lee: si esta instancia muere, otra la retoma después.
            await using (var cmd = conn.Comando(tx, """
                with candidatas as (
                    select l.conexion_id from conexion_lectura l join conexion c on c.id = l.conexion_id
                    where c.activa and c.tipo = 'lectura'
                      and (l.siguiente_lectura_en <= now() or exists (select 1 from solicitud_sincronizacion s
                           where s.conexion_id = l.conexion_id and s.estado = 'pendiente'))
                    order by l.siguiente_lectura_en limit @n
                    for update of l skip locked)
                update conexion_lectura l set siguiente_lectura_en = now() + interval '10 minutes'
                from candidatas where l.conexion_id = candidatas.conexion_id
                returning l.conexion_id
                """, ("n", LecturasSimultaneas)))
            {
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct)) tomadas.Add(r.GetInt64(0));
            }
            if (tomadas.Count > 0)
            {
                await using var cmd = conn.Comando(tx,
                    "update solicitud_sincronizacion set estado = 'en_curso', tomada_en = now() " +
                    "where conexion_id = any(@ids) and estado = 'pendiente' returning conexion_id, id",
                    ("ids", tomadas.ToArray()));
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct)) solicitudes[r.GetInt64(0)] = r.GetInt64(1);
            }
            await tx.CommitAsync(ct);
        }

        await Task.WhenAll(tomadas.Select(async id =>
        {
            var resultado = await LeerAsync(id, ct);
            if (solicitudes.TryGetValue(id, out var solicitud))
            {
                await using var cmd = ds.Comando(
                    "update solicitud_sincronizacion set estado = @e, terminada_en = now(), mensaje = @m where id = @id and estado = 'en_curso'",
                    ("e", resultado.Ok ? "completada" : "fallida"), ("m", resultado.Mensaje), ("id", solicitud));
                await cmd.ExecuteNonQueryAsync(ct);
            }
        }));
        return tomadas.Count;
    }

    // Una lectura completa de la conexión. Nunca lanza: el resultado (o el error) queda en conexion_lectura.
    public async Task<ResultadoLectura> LeerAsync(long conexionId, CancellationToken ct)
    {
        long org;
        int intervalo;
        AccesoFuente acceso;
        await using (var cmd = ds.Comando(
            "select c.organizacion_id, l.host, l.puerto, l.base_datos, l.usuario, l.clave_cifrada, l.vista, l.intervalo_minutos " +
            "from conexion c join conexion_lectura l on l.conexion_id = c.id where c.id = @c and c.activa and c.tipo = 'lectura'",
            ("c", conexionId)))
        {
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return new ResultadoLectura(false, "La conexión no existe o está revocada.");
            org = r.GetInt64(0);
            intervalo = r.GetInt32(7);
            acceso = new AccesoFuente(r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6));
        }

        try
        {
            acceso = acceso with { Clave = Descifrar(acceso.Clave) };
            var vista = FuenteLectura.CitarVista(acceso.Vista)
                ?? throw new ErrorLectura("vista_invalida", "El nombre de la vista guardado no es válido.");
            var (conn, tx) = await FuenteLectura.AbrirAsync(acceso, PermitirRedesPrivadas, ct);
            string mensaje;
            await using (conn)
            await using (tx)
                mensaje = await SincronizarAsync(conn, tx, vista, org, conexionId, ct);

            await using (var cmd = ds.Comando(
                "update conexion_lectura set ultima_lectura_en = now(), ultimo_intento_en = now(), ultimo_resultado = @m, " +
                "ultimo_error = null, siguiente_lectura_en = now() + make_interval(mins => @i) where conexion_id = @c; " +
                "update conexion set ultimo_uso = now() where id = @c",
                ("m", mensaje), ("i", intervalo), ("c", conexionId)))
                await cmd.ExecuteNonQueryAsync(ct);
            return new ResultadoLectura(true, mensaje);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var mensaje = ex is ErrorLectura e ? e.Message : "Error inesperado al leer la fuente.";
            if (ex is not ErrorLectura)
                log.LogError(ex, "Error inesperado leyendo la conexión {ConexionId}", conexionId);
            await using var cmd = ds.Comando(
                "update conexion_lectura set ultimo_intento_en = now(), ultimo_error = @m, " +
                "siguiente_lectura_en = now() + make_interval(mins => @i) where conexion_id = @c",
                ("m", mensaje), ("i", intervalo), ("c", conexionId));
            await cmd.ExecuteNonQueryAsync(CancellationToken.None);
            return new ResultadoLectura(false, mensaje);
        }
    }

    private async Task<string> SincronizarAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string vista,
        long org, long conexionId, CancellationToken ct)
    {
        // 1. Inventario de la fuente (sin bajar los XML) y comparación con lo recibido.
        var (filas, ignoradas) = await FuenteLectura.InventarioAsync(conn, tx, vista, ct);
        var comparacion = await ServicioSincronizacion.GuardarAsync(ds, org, conexionId,
            filas.Select(f => (f.Clave, (string?)f.Hash)).ToList(), maximoDiferencias: FuenteLectura.MaximoFilas);

        // 2. Lo que falta o cambió, hasta el máximo por lectura (el resto queda para la siguiente).
        var estados = comparacion.Diferencias
            .Where(d => d.Estado is EstadosSincronizacion.Falta or EstadosSincronizacion.Desactualizada)
            .ToDictionary(d => d.Clave, d => d.Estado);
        var porTraer = filas.Where(f => estados.ContainsKey(f.Clave)).ToList();
        var traidas = porTraer.Count == 0 ? []
            : await FuenteLectura.TraerAsync(conn, tx, vista, porTraer, MaximoPorLectura, LectorDte.TamanoMaximo, ct);

        // 3. Cada XML entra igual que si lo hubiera enviado una herramienta.
        int nuevas = 0, actualizadas = 0, rechazadas = 0, grandes = 0;
        foreach (var (fila, xml) in traidas)
        {
            if (xml is null) { grandes++; continue; }
            var entrega = await ServicioRecepcion.RecibirAsync(ds, org, conexionId,
                $"{fila.Rut}_{fila.Tipo}_{fila.Folio}.xml", "application/xml", xml);
            if (!entrega.Repetida && entrega.Documentos.Count > 0) procesamiento.Despertar();
            if (entrega.Estado == EstadosEntrega.Rechazada) rechazadas++;
            else if (estados[fila.Clave] == EstadosSincronizacion.Falta) nuevas++;
            else actualizadas++;
        }

        var final = (await ServicioSincronizacion.CompararAsync(ds, org, conexionId, maximoDiferencias: 0))!;
        var partes = new List<string> { $"{nuevas} nuevas", $"{actualizadas} actualizadas" };
        if (rechazadas > 0) partes.Add($"{rechazadas} rechazadas");
        if (grandes > 0) partes.Add($"{grandes} de más de 2 MB sin traer");
        if (ignoradas > 0) partes.Add($"{ignoradas} filas con clave inválida o repetida");
        var restantes = porTraer.Count - traidas.Count;
        if (restantes > 0) partes.Add($"quedan {restantes} para la próxima lectura");
        return $"{string.Join(", ", partes)} · {final.AlDia} de {final.EnFuente} al día";
    }
}

// Revisa cada 30 s (o al instante, si lo despiertan) qué conexiones de lectura toca leer.
// Lectura:Automatica=false lo apaga (las pruebas llaman a ProcesarPendientesAsync directamente).
public sealed class LectorEnSegundoPlano(ServicioLectura lectura, IConfiguration config, ILogger<LectorEnSegundoPlano> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!config.GetValue("Lectura:Automatica", true)) return;
        var pausa = TimeSpan.FromSeconds(config.GetValue("Lectura:SegundosEntreRevisiones", 30));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Mientras haya trabajo se sigue sin pausa.
                while (await lectura.ProcesarPendientesAsync(ct) > 0) { }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Error en el lector de conexiones");
            }
            await lectura.EsperarAsync(pausa, ct);
        }
    }
}
