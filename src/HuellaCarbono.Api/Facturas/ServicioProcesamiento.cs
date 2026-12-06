using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Seguridad;
using HuellaCarbono.Motor;
using Npgsql;

namespace HuellaCarbono.Api.Facturas;

public static class EstadosDocumento
{
    public const string Pendiente = "pendiente";
    public const string Procesado = "procesado";
    public const string PorAsignar = "por_asignar";     // falta algo que el admin puede resolver (regla, período)
    public const string Rechazado = "rechazado";        // conflicto: período cerrado, registro aprobado, factura ya registrada a mano
    public const string Reemplazado = "reemplazado";    // llegó una versión más nueva del mismo documento
}

// Procesamiento automático (MAPA-facturas-automaticas.md): cada documento recibido se convierte en registros de
// actividad con las reglas de facturas, se calcula y queda en el historial con la conexión como autor.
// Nunca adivina: si falta una regla o hay un conflicto, el documento queda «por asignar» o «rechazado» con el motivo,
// y se reintenta cuando cambian las reglas o los períodos (o con «Reprocesar»).
public sealed class ServicioProcesamiento(NpgsqlDataSource ds, ILogger<ServicioProcesamiento> log)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _despertar = new(0, 1);

    public void Despertar()
    {
        try { _despertar.Release(); } catch (SemaphoreFullException) { }
    }

    public async Task EsperarAsync(TimeSpan maximo, CancellationToken ct)
    {
        try { await _despertar.WaitAsync(maximo, ct); } catch (OperationCanceledException) { }
    }

    // Vuelve a poner en cola lo que quedó por asignar o rechazado (cambiaron las reglas, se creó o reabrió un período,
    // o el admin apretó «Reprocesar»). Las versiones viejas de un documento se descartan al procesar.
    public static async Task<int> ReintentarAsync(NpgsqlDataSource ds, long organizacionId)
    {
        await using var cmd = ds.Comando(
            "update entrega_documento d set estado = 'pendiente', motivos = '[]', resultado = null " +
            "from entrega e where e.id = d.entrega_id and e.organizacion_id = @o and d.estado in ('por_asignar', 'rechazado')",
            ("o", organizacionId));
        return await cmd.ExecuteNonQueryAsync();
    }

    // Procesa documentos pendientes, uno por transacción, hasta que no quede ninguno (o el máximo).
    public async Task<int> ProcesarPendientesAsync(CancellationToken ct, int maximo = 500)
    {
        var contextos = new Dictionary<long, (ContextoAsignacion Contexto, Dictionary<int, string> Alcances)>();
        var procesados = 0;
        while (procesados < maximo && await ProcesarSiguienteAsync(contextos, ct)) procesados++;
        return procesados;
    }

    private sealed record Pendiente(long Id, int Indice, string Clave, long EntregaId, long Org, byte[] Contenido,
        string Archivo, string Hash, long Autor);

    private sealed record Existente(long Id, string Estado, string? Documento, long InstalacionId, int CategoriaId,
        decimal Cantidad, string Unidad, DateOnly Inicio, DateOnly Fin, long PeriodoId, bool PeriodoBloqueado);

    private async Task<bool> ProcesarSiguienteAsync(
        Dictionary<long, (ContextoAsignacion, Dictionary<int, string>)> contextos, CancellationToken ct)
    {
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        // En orden de llegada; varias instancias toman documentos distintos.
        Pendiente? p = null;
        await using (var cmd = conn.Comando(tx,
            "select d.id, d.indice, d.clave, e.id, e.organizacion_id, e.contenido, e.archivo, e.hash_sha256, c.usuario_id " +
            "from entrega_documento d join entrega e on e.id = d.entrega_id join conexion c on c.id = e.conexion_id " +
            "where d.estado = 'pendiente' order by e.id, d.indice limit 1 for update of d skip locked"))
        {
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
                p = new Pendiente(r.GetInt64(0), r.GetInt32(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                    r.GetFieldValue<byte[]>(5), r.GetString(6), r.GetString(7), r.GetInt64(8));
        }
        if (p is null) return false;

        string estado, resultado;
        List<MotivoPendiente> motivos;
        try
        {
            (estado, resultado, motivos) = await ProcesarAsync(conn, tx, p, contextos, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Un error inesperado no debe trabar la cola: el documento queda rechazado con el motivo y se sigue.
            log.LogError(ex, "Error procesando el documento {Documento} ({Clave})", p.Id, p.Clave);
            await tx.RollbackAsync(ct);
            await using var marcar = ds.Comando(
                "update entrega_documento set estado = 'rechazado', procesado_en = now(), resultado = null, motivos = @m::jsonb where id = @id",
                ("m", JsonSerializer.Serialize(new[] { new MotivoPendiente("error_interno",
                    "No se pudo procesar por un error interno. Usa «Reprocesar»; si se repite, avisa a soporte.") }, Json)),
                ("id", p.Id));
            await marcar.ExecuteNonQueryAsync(ct);
            return true;
        }

        await using (var cmd = conn.Comando(tx,
            "update entrega_documento set estado = @e, resultado = @r, motivos = @m::jsonb, procesado_en = now() where id = @id",
            ("e", estado), ("r", resultado), ("m", JsonSerializer.Serialize(motivos, Json)), ("id", p.Id)))
            await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private async Task<(string Estado, string Resultado, List<MotivoPendiente> Motivos)> ProcesarAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Pendiente p,
        Dictionary<long, (ContextoAsignacion Contexto, Dictionary<int, string> Alcances)> contextos, CancellationToken ct)
    {
        static (string, string, List<MotivoPendiente>) PorAsignar(params MotivoPendiente[] m) => (EstadosDocumento.PorAsignar, "", m.ToList());
        static (string, string, List<MotivoPendiente>) Rechazado(string codigo, string mensaje) =>
            (EstadosDocumento.Rechazado, "", [new MotivoPendiente(codigo, mensaje)]);

        // Si ya llegó una versión más nueva del mismo documento, esta no se aplica.
        await using (var cmd = conn.Comando(tx,
            "select exists (select 1 from entrega_documento d join entrega e on e.id = d.entrega_id " +
            "where e.organizacion_id = @o and d.clave = @c and e.id > @e)", ("o", p.Org), ("c", p.Clave), ("e", p.EntregaId)))
            if ((bool)(await cmd.ExecuteScalarAsync(ct))!)
                return (EstadosDocumento.Reemplazado, "Llegó una versión más nueva de este documento.", []);

        var documento = LectorDte.Leer(p.Contenido).Documentos.FirstOrDefault(d => d.Indice == p.Indice);
        if (documento is null) return Rechazado("no_legible", "No se pudo volver a leer el documento del archivo recibido.");

        // Una nota de crédito o débito se aplica a la factura que corrige: se recalcula la factura con todas sus notas.
        var esNota = AplicacionNotas.EsNota(documento);
        var factura = documento;
        var claveBase = p.Clave;
        var documentoBaseId = p.Id;
        if (esNota)
        {
            var nombreNota = Mayuscula(AplicacionNotas.Nombre(documento));
            if (AplicacionNotas.Referida(documento) is not { } referida)
                return PorAsignar(new MotivoPendiente("nota_sin_referencia",
                    $"{nombreNota} no indica qué factura corrige. Ajusta a mano el registro que corresponda."));
            await using (var cmd = conn.Comando(tx, "update entrega_documento set referencia_clave = @r where id = @id",
                ("r", referida.Clave), ("id", p.Id)))
                await cmd.ExecuteNonQueryAsync(ct);

            var corregida = await BuscarFacturaAsync(conn, tx, p.Org, referida.Clave, ct);
            if (corregida is null)
                return PorAsignar(new MotivoPendiente("factura_no_recibida",
                    $"{nombreNota} corrige el documento {referida.Clave}, que todavía no llega. Se aplicará sola cuando llegue."));
            if (corregida.Estado == EstadosDocumento.Pendiente)
                return PorAsignar(new MotivoPendiente("factura_en_cola",
                    $"{nombreNota} se aplicará en cuanto se registre {AplicacionNotas.Nombre(corregida.Documento)}."));
            (factura, claveBase, documentoBaseId) = (corregida.Documento, corregida.Documento.Clave, corregida.Id);
        }

        if (!contextos.TryGetValue(p.Org, out var ctx))
        {
            var alcances = new Dictionary<int, string>();
            await using (var cmd = ds.Comando("select id, alcance::text from categoria_emision"))
            {
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct)) alcances[r.GetInt16(0)] = r.GetString(1);
            }
            ctx = (await RepoReglas.CargarContextoAsync(ds, p.Org), alcances);
            contextos[p.Org] = ctx;
        }

        var notas = await CargarNotasAsync(conn, tx, p.Org, claveBase, ct);
        var asignacion = MotorAsignacion.Asignar(factura, ctx.Contexto);
        ResultadoNotas aplicadas;
        if (asignacion.Pendientes.Count > 0)
        {
            // Una factura anulada no necesita reglas: no deja registros.
            aplicadas = AplicacionNotas.Aplicar(factura, [], notas.Select(n => n.Nota).ToList(), ctx.Contexto);
            if (aplicadas.AnuladaPor is null)
                return esNota
                    ? PorAsignar(new MotivoPendiente("factura_por_asignar",
                        $"{Mayuscula(AplicacionNotas.Nombre(factura))}, que esta nota corrige, está por asignar. La nota se aplicará cuando se registre."))
                    : PorAsignar([.. asignacion.Pendientes]);
        }
        else
            aplicadas = AplicacionNotas.Aplicar(factura, asignacion.Registros, notas.Select(n => n.Nota).ToList(), ctx.Contexto);
        if (esNota && aplicadas.Fallidas.TryGetValue(p.Clave, out var fallas)) return PorAsignar([.. fallas]);
        var propuestos = aplicadas.Registros;
        var queCambio = esNota
            ? $"{Mayuscula(AplicacionNotas.Nombre(documento))} corrige {AplicacionNotas.Nombre(factura)}"
            : "La factura cambió";

        // Período del año de inicio del consumo (una factura anulada no crea ni actualiza registros).
        long periodoId = 0;
        if (propuestos.Count > 0)
        {
            var anio = propuestos[0].FechaInicio.Year;
            await using var cmd = conn.Comando(tx,
                "select id, bloqueado from periodo_reporte where organizacion_id = @o and anio = @a", ("o", p.Org), ("a", (short)anio));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct))
                return PorAsignar(new MotivoPendiente("sin_periodo",
                    $"No existe el período {anio}. Créalo en el inventario y la factura se procesará sola."));
            if (r.GetBoolean(1))
                return Rechazado("periodo_cerrado", $"El período {anio} está cerrado. Si hay que incluir esta factura, reabre el período.");
            periodoId = r.GetInt64(0);
        }

        // Un bloqueo por organización: el número de documento no se repite (igual que el formulario y la importación).
        await ServicioRegistros.BloquearDocumentosAsync(conn, tx, p.Org);

        // Registros que salieron de versiones anteriores de este mismo documento.
        var existentes = new List<Existente>();
        await using (var cmd = conn.Comando(tx,
            "select r.id, r.estado::text, r.referencia_doc, r.instalacion_id, r.categoria_id, r.cantidad, r.unidad, " +
            "r.fecha_inicio, r.fecha_fin, r.periodo_id, pr.bloqueado " +
            "from registro_actividad r join entrega_documento d on d.id = r.entrega_documento_id " +
            "join entrega e on e.id = d.entrega_id join periodo_reporte pr on pr.id = r.periodo_id " +
            "where e.organizacion_id = @o and d.clave = @c order by r.id for update of r", ("o", p.Org), ("c", claveBase)))
        {
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                existentes.Add(new Existente(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetInt64(3),
                    r.GetInt16(4), r.GetDecimal(5), r.GetString(6), r.GetFieldValue<DateOnly>(7), r.GetFieldValue<DateOnly>(8),
                    r.GetInt64(9), r.GetBoolean(10)));
        }
        if (existentes.FirstOrDefault(e => e.Estado is "aprobado" or "bloqueado") is { } aprobado)
            return Rechazado("registro_aprobado",
                $"{queCambio}, pero su registro N.º {aprobado.Id} ya está {aprobado.Estado}. Devuélvelo a borrador para que se actualice.");
        if (existentes.Any(e => e.PeriodoBloqueado))
            return Rechazado("periodo_cerrado", $"{queCambio}, pero su registro está en un período cerrado. Reabre el período para actualizarlo.");

        // Una factura registrada a mano (u otra con el mismo número) no se pisa.
        var propios = existentes.Select(e => e.Id).ToHashSet();
        var usados = await ServicioRegistros.BuscarDocumentosAsync(conn, tx, p.Org, propuestos.Select(r => r.Documento).ToList());
        if (usados.Values.FirstOrDefault(u => !propios.Contains(u.Id)) is { } ajeno)
            return Rechazado("documento_duplicado", ServicioRegistros.MensajeDocumentoDuplicado(ajeno));

        var porDocumento = existentes.Where(e => e.Documento is not null)
            .ToDictionary(e => e.Documento!.ToLowerInvariant());
        var factores = ctx.Contexto.Factores;
        var regiones = ctx.Contexto.Instalaciones.ToDictionary(i => i.Id, i => i.Region);
        int creados = 0, actualizados = 0, iguales = 0, eliminados = 0;

        foreach (var nuevo in propuestos)
        {
            long registroId;
            if (porDocumento.Remove(nuevo.Documento.ToLowerInvariant(), out var previo))
            {
                registroId = previo.Id;
                var igual = previo.InstalacionId == nuevo.InstalacionId && previo.CategoriaId == nuevo.CategoriaId
                    && previo.Cantidad == nuevo.Cantidad && previo.Unidad == nuevo.Unidad && previo.Inicio == nuevo.FechaInicio
                    && previo.Fin == nuevo.FechaFin && previo.PeriodoId == periodoId;
                if (igual)
                {
                    iguales++;
                    await using var enlazar = conn.Comando(tx,
                        "update registro_actividad set entrega_documento_id = @d where id = @id", ("d", documentoBaseId), ("id", registroId));
                    await enlazar.ExecuteNonQueryAsync(ct);
                }
                else
                {
                    // Como una edición manual: vuelve a borrador (si estaba revisado) y queda en el historial.
                    await using var editar = conn.Comando(tx, """
                        with antes as (select to_jsonb(r) as j from registro_actividad r where r.id = @id),
                        nuevo as (
                            update registro_actividad set instalacion_id = @i, periodo_id = @p, categoria_id = @c, cantidad = @q,
                                unidad = @u, fecha_inicio = @fi, fecha_fin = @ff, estado = 'borrador', entrega_documento_id = @d
                            where id = @id returning *)
                        insert into log_auditoria (usuario_id, entidad, entidad_id, accion, antes, despues)
                        select @autor, 'registro_actividad', @id, 'editar', (select j from antes), to_jsonb(n) from nuevo n
                        """,
                        ("id", registroId), ("i", nuevo.InstalacionId), ("p", periodoId), ("c", (short)nuevo.CategoriaId),
                        ("q", nuevo.Cantidad), ("u", nuevo.Unidad), ("fi", nuevo.FechaInicio), ("ff", nuevo.FechaFin),
                        ("d", documentoBaseId), ("autor", p.Autor));
                    await editar.ExecuteNonQueryAsync(ct);
                    actualizados++;
                }
            }
            else
            {
                await using (var insertar = conn.Comando(tx,
                    "insert into registro_actividad (instalacion_id, periodo_id, categoria_id, fecha_inicio, fecha_fin, cantidad, unidad, " +
                    "referencia_doc, creado_por, entrega_documento_id) values (@i, @p, @c, @fi, @ff, @q, @u, @doc, @autor, @d) returning id",
                    ("i", nuevo.InstalacionId), ("p", periodoId), ("c", (short)nuevo.CategoriaId), ("fi", nuevo.FechaInicio),
                    ("ff", nuevo.FechaFin), ("q", nuevo.Cantidad), ("u", nuevo.Unidad), ("doc", nuevo.Documento),
                    ("autor", p.Autor), ("d", documentoBaseId)))
                    registroId = (long)(await insertar.ExecuteScalarAsync(ct))!;
                await using (var auditar = conn.Comando(tx,
                    "insert into log_auditoria (usuario_id, entidad, entidad_id, accion, antes, despues) " +
                    "select @autor, 'registro_actividad', r.id, 'crear', null, to_jsonb(r) from registro_actividad r where r.id = @id",
                    ("autor", p.Autor), ("id", registroId)))
                    await auditar.ExecuteNonQueryAsync(ct);
                creados++;
            }

            // La factura queda como evidencia del registro (una vez por archivo).
            await using (var evidencia = conn.Comando(tx,
                "insert into evidencia (registro_id, nombre_archivo, hash_sha256, tipo_contenido, tamano, contenido, subido_por) " +
                "values (@r, @n, @h, 'application/xml', @t, @b, @autor) on conflict (registro_id, hash_sha256) do nothing",
                ("r", registroId), ("n", p.Archivo), ("h", p.Hash), ("t", p.Contenido.Length), ("b", p.Contenido), ("autor", p.Autor)))
                await evidencia.ExecuteNonQueryAsync(ct);

            await CalcularAsync(conn, tx, registroId, nuevo, regiones.GetValueOrDefault(nuevo.InstalacionId), factores, ctx.Alcances, ct);
        }

        // Líneas que ya no están en la nueva versión de la factura.
        foreach (var sobra in porDocumento.Values)
        {
            await using var eliminar = conn.Comando(tx, """
                insert into log_auditoria (usuario_id, entidad, entidad_id, accion, antes, despues)
                select @autor, 'registro_actividad', r.id, 'eliminar', to_jsonb(r), null from registro_actividad r where r.id = @id;
                delete from calculo_emision where registro_id = @id;
                delete from evidencia where registro_id = @id;
                delete from registro_actividad where id = @id;
                """, ("autor", p.Autor), ("id", sobra.Id));
            await eliminar.ExecuteNonQueryAsync(ct);
            eliminados++;
        }

        var partes = new List<string>();
        if (creados > 0) partes.Add(creados == 1 ? "1 registro creado" : $"{creados} registros creados");
        if (actualizados > 0) partes.Add(actualizados == 1 ? "1 registro actualizado" : $"{actualizados} registros actualizados");
        if (eliminados > 0) partes.Add(eliminados == 1 ? "1 registro eliminado" : $"{eliminados} registros eliminados");
        if (partes.Count == 0) partes.Add("sin cambios");
        var ignorados = asignacion.Ignorados.Count;
        if (ignorados > 0 && aplicadas.AnuladaPor is null)
            partes.Add(ignorados == 1 ? "1 ítem sin regla ignorado" : $"{ignorados} ítems sin regla ignorados");

        if (esNota)
        {
            var efecto = aplicadas.Efectos.GetValueOrDefault(p.Clave, "Aplicada.");
            return (EstadosDocumento.Procesado, partes is ["sin cambios"] ? efecto : $"{efecto} {Mayuscula(string.Join(", ", partes))}.", []);
        }

        if (aplicadas.AnuladaPor is { } anuladora) partes.Insert(0, $"anulada por {AplicacionNotas.Nombre(anuladora.Nota)}");
        else if (aplicadas.Aplicadas > 0) partes.Add(aplicadas.Aplicadas == 1 ? "1 nota aplicada" : $"{aplicadas.Aplicadas} notas aplicadas");

        // Una nota ya aplicada que con esta versión de la factura no se puede aplicar queda por asignar, con el motivo.
        foreach (var n in notas.Where(n => n.Estado == EstadosDocumento.Procesado))
        {
            if (!aplicadas.Fallidas.TryGetValue(n.Nota.Nota.Clave, out var motivosNota)) continue;
            await using var marcar = conn.Comando(tx,
                "update entrega_documento set estado = 'por_asignar', resultado = null, motivos = @m::jsonb, procesado_en = now() where id = @id",
                ("m", JsonSerializer.Serialize(motivosNota, Json)), ("id", n.Id));
            await marcar.ExecuteNonQueryAsync(ct);
        }

        // Las notas que esperaban a esta factura (o que fallaron por ella) se vuelven a procesar.
        var esperando = notas.Where(n => n.Estado is EstadosDocumento.PorAsignar or EstadosDocumento.Rechazado).Select(n => n.Id).ToArray();
        if (esperando.Length > 0)
        {
            await using var cola = conn.Comando(tx,
                "update entrega_documento set estado = 'pendiente', motivos = '[]', resultado = null where id = any(@ids)", ("ids", esperando));
            await cola.ExecuteNonQueryAsync(ct);
        }
        return (EstadosDocumento.Procesado, Mayuscula(string.Join(", ", partes)), []);
    }

    private static string Mayuscula(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private sealed record DocumentoGuardado(long Id, string Estado, DocumentoDte Documento);
    private sealed record NotaGuardada(long Id, string Estado, NotaRecibida Nota);

    // Última versión recibida de un documento, sin «reemplazado».
    private static async Task<(long Id, string Estado, int Tipo, string? Referencia, DocumentoDte? Documento)?> UltimaVersionAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, long org, string clave, CancellationToken ct)
    {
        await using var cmd = conn.Comando(tx,
            "select d.id, d.estado, d.tipo_dte, d.referencia_clave, d.indice, e.contenido " +
            "from entrega_documento d join entrega e on e.id = d.entrega_id " +
            "where e.organizacion_id = @o and d.clave = @c and d.estado <> 'reemplazado' order by e.id desc, d.indice desc limit 1",
            ("o", org), ("c", clave));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        var indice = r.GetInt32(4);
        var documento = LectorDte.Leer(r.GetFieldValue<byte[]>(5)).Documentos.FirstOrDefault(d => d.Indice == indice);
        return (r.GetInt64(0), r.GetString(1), r.GetInt16(2), r.IsDBNull(3) ? null : r.GetString(3), documento);
    }

    // La factura que corrige una nota, siguiendo la cadena si la nota corrige a otra nota. null si no llegó.
    private static async Task<DocumentoGuardado?> BuscarFacturaAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long org,
        string clave, CancellationToken ct)
    {
        for (var nivel = 0; nivel < 5; nivel++)
        {
            if (await UltimaVersionAsync(conn, tx, org, clave, ct) is not { Documento: { } doc } v) return null;
            if (!AplicacionNotas.EsNota(doc)) return new DocumentoGuardado(v.Id, v.Estado, doc);
            if (v.Referencia is null) return null;
            clave = v.Referencia;
        }
        return null;
    }

    // Notas que corrigen la factura (directamente o a través de otra nota), en su última versión.
    private static async Task<List<NotaGuardada>> CargarNotasAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long org,
        string claveFactura, CancellationToken ct)
    {
        var notas = new List<NotaGuardada>();
        await using var cmd = conn.Comando(tx, """
            with recursive ultimas as (
                select distinct on (d.clave) d.id, d.clave, d.referencia_clave, d.indice, d.estado, d.entrega_id
                from entrega_documento d join entrega e on e.id = d.entrega_id
                where e.organizacion_id = @o and d.estado <> 'reemplazado' and d.referencia_clave is not null
                order by d.clave, e.id desc, d.indice desc),
            grupo as (
                select * from ultimas where referencia_clave = @c
                union
                select u.* from ultimas u join grupo g on u.referencia_clave = g.clave)
            select g.id, g.estado, g.referencia_clave, g.indice, e.contenido from grupo g join entrega e on e.id = g.entrega_id
            """, ("o", org), ("c", claveFactura));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var indice = r.GetInt32(3);
            var doc = LectorDte.Leer(r.GetFieldValue<byte[]>(4)).Documentos.FirstOrDefault(d => d.Indice == indice);
            if (doc is null || !AplicacionNotas.EsNota(doc)) continue;
            notas.Add(new NotaGuardada(r.GetInt64(0), r.GetString(1),
                new NotaRecibida(doc, r.GetString(2), AplicacionNotas.Referida(doc)?.Codigo)));
        }
        return notas;
    }

    // Igual que «Calcular» del período, pero solo para este registro: el cálculo anterior deja de estar vigente.
    private static async Task CalcularAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long registroId, RegistroPropuesto nuevo,
        string? region, IReadOnlyList<Factor> factores, Dictionary<int, string> alcances, CancellationToken ct)
    {
        await using (var anular = conn.Comando(tx,
            "update calculo_emision set vigente = false where vigente and registro_id = @r", ("r", registroId)))
            await anular.ExecuteNonQueryAsync(ct);

        var registro = new Registro(registroId, nuevo.CategoriaId, alcances[nuevo.CategoriaId], nuevo.Cantidad, nuevo.Unidad, nuevo.FechaInicio);
        if (MotorCalculo.SeleccionarFactor(factores, registro, region) is not { } factor) return;   // se verá como «sin factor»
        Resultado resultado;
        try { resultado = MotorCalculo.Calcular(registro, factor, registro.Alcance == "2" ? MetodoAlcance2.Ubicacion : null); }
        catch (Exception ex) when (ex is ErrorCalculoException or ErrorUnidadException) { return; }

        await using var insertar = conn.Comando(tx,
            "insert into calculo_emision (registro_id, factor_id, metodo_alcance2, cantidad_normalizada, kg_co2e) " +
            "values (@r, @f, @m::metodo_alcance2, @c, @k)",
            ("r", registroId), ("f", resultado.FactorId), ("m", resultado.MetodoAlcance2?.ToString().ToLowerInvariant()),
            ("c", resultado.CantidadNormalizada), ("k", resultado.KgCo2e));
        await insertar.ExecuteNonQueryAsync(ct);
    }
}

// Procesa lo recibido en cuanto llega (lo despiertan la recepción y la lectura) y, por si acaso, cada 30 s.
// Procesamiento:Automatico=false lo apaga (las pruebas llaman a ProcesarPendientesAsync directamente).
public sealed class ProcesadorEnSegundoPlano(ServicioProcesamiento servicio, IConfiguration config,
    ILogger<ProcesadorEnSegundoPlano> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!config.GetValue("Procesamiento:Automatico", true)) return;
        while (!ct.IsCancellationRequested)
        {
            try { await servicio.ProcesarPendientesAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Error en el procesamiento de facturas"); }
            await servicio.EsperarAsync(TimeSpan.FromSeconds(30), ct);
        }
    }
}

// Tras un cambio que puede destrabar facturas (reglas, períodos), las «por asignar» y «rechazadas» vuelven a la cola.
public sealed class ReintentarFacturasFiltro : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var resultado = await next(ctx);
        var http = ctx.HttpContext;
        var exito = resultado is not IStatusCodeHttpResult { StatusCode: >= 300 };
        if (exito && !HttpMethods.IsGet(http.Request.Method)
            && long.TryParse(http.User.FindFirst(ClaimsExtensiones.ClaimOrg)?.Value, out var org))
        {
            var ds = http.RequestServices.GetRequiredService<NpgsqlDataSource>();
            if (await ServicioProcesamiento.ReintentarAsync(ds, org) > 0)
                http.RequestServices.GetRequiredService<ServicioProcesamiento>().Despertar();
        }
        return resultado;
    }
}
