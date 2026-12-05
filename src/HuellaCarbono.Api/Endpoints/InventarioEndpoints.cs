using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Facturas;
using HuellaCarbono.Api.Exportacion;
using HuellaCarbono.Api.Seguridad;
using HuellaCarbono.Motor;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

public static class InventarioEndpoints
{
    public static void MapInventario(this RouteGroupBuilder api)
    {
        var lectura = api.MapGroup("").RequireAuthorization("Sesion");
        var escritura = api.MapGroup("").RequireAuthorization("Escritura");
        var administracion = api.MapGroup("").RequireAuthorization("Admin");
        var revision = api.MapGroup("").RequireAuthorization("Revision");

        // Flujo de revisión (reglas en ReglasRevision): solo el revisor.
        revision.MapPost("/registros/{id:long}/transicion", async (long id, DatosTransicion d, ClaimsPrincipal user,
            NpgsqlDataSource ds) =>
        {
            var (estado, motivo) = Normalizar(d.Estado, d.Motivo);
            if (ErrorDeMotivo(estado, motivo) is { } errorMotivo) return errorMotivo;

            var u = user.Usuario();
            var (resultado, actual) = await ServicioRevision.TransicionarAsync(ds, u.OrganizacionId, u.Id, id, estado, motivo);
            return resultado switch
            {
                ResultadoTransicion.Cambiado => Results.Ok(new { id, estado = actual }),
                ResultadoTransicion.NoExiste => Resp.Error(404, "no_existe", "El registro no existe"),
                ResultadoTransicion.PeriodoBloqueado =>
                    Resp.Error(409, "periodo_bloqueado", "El período está cerrado y no admite cambios"),
                _ => Resp.Error(409, "transicion_invalida", $"Un registro en estado «{actual}» no puede pasar a «{estado}»."),
            };
        });

        // Selección múltiple: la misma transición para varios registros. Cada registro se procesa por separado
        // (con su propia transacción y su entrada en el historial): los que no pueden cambiar se informan en
        // `rechazados` sin impedir que cambien los demás.
        revision.MapPost("/registros/transicion", async (DatosTransicionLote d, ClaimsPrincipal user, NpgsqlDataSource ds) =>
        {
            var ids = (d.Ids ?? []).Distinct().ToList();
            if (ids.Count == 0)
                return Resp.Error(400, "datos_invalidos", "Selecciona al menos un registro.");
            if (ids.Count > MaximoTransicionLote)
                return Resp.Error(400, "datos_invalidos", $"Se pueden cambiar hasta {MaximoTransicionLote} registros a la vez.");
            var (estado, motivo) = Normalizar(d.Estado, d.Motivo);
            if (ErrorDeMotivo(estado, motivo) is { } errorMotivo) return errorMotivo;

            var u = user.Usuario();
            var cambiados = new List<long>();
            var rechazados = new List<object>();
            foreach (var id in ids)
            {
                var (resultado, actual) = await ServicioRevision.TransicionarAsync(ds, u.OrganizacionId, u.Id, id, estado, motivo);
                switch (resultado)
                {
                    case ResultadoTransicion.Cambiado:
                        cambiados.Add(id);
                        break;
                    case ResultadoTransicion.NoExiste:
                        rechazados.Add(new { id, codigo = "no_existe", mensaje = "El registro no existe" });
                        break;
                    case ResultadoTransicion.PeriodoBloqueado:
                        rechazados.Add(new { id, codigo = "periodo_bloqueado", mensaje = "El período está cerrado y no admite cambios" });
                        break;
                    default:
                        rechazados.Add(new { id, codigo = "transicion_invalida", estado = actual,
                            mensaje = $"Un registro en estado «{actual}» no puede pasar a «{estado}»." });
                        break;
                }
            }
            return Results.Ok(new { estado, cambiados, rechazados });
        });

        administracion.MapPost("/periodos", async (NuevoPeriodo n, ClaimsPrincipal user, NpgsqlDataSource ds) =>
        {
            var maximo = DateTime.UtcNow.Year + 1;
            if (n.Anio is not { } anio || anio < AnioMinimoPeriodo || anio > maximo)
                return Resp.Error(400, "datos_invalidos", $"El año debe estar entre {AnioMinimoPeriodo} y {maximo}.");

            var u = user.Usuario();
            await using var conn = await ds.OpenConnectionAsync();
            await using var tx = await conn.BeginTransactionAsync();
            long id;
            try
            {
                await using var cmd = conn.Comando(tx,
                    "insert into periodo_reporte (organizacion_id, anio) values (@o, @a) returning id",
                    ("o", u.OrganizacionId), ("a", (short)anio));
                id = (long)(await cmd.ExecuteScalarAsync())!;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return Resp.Error(409, "duplicado", $"Ya existe el período {anio}.");
            }

            await Db.AuditarAsync(conn, tx, u.Id, "periodo", id, "crear", null,
                JsonSerializer.Serialize(new { anio, bloqueado = false }));
            await tx.CommitAsync();
            return Results.Created($"/api/v1/periodos/{id}", new { id, anio, bloqueado = false });
        }).AddEndpointFilter<ReintentarFacturasFiltro>();   // facturas «sin período» se procesan solas

        lectura.MapGet("/instalaciones", async (ClaimsPrincipal user, NpgsqlDataSource ds) =>
        {
            await using var cmd = ds.Comando(
                "select id, nombre, tipo, pais, region from instalacion where organizacion_id = @org order by id",
                ("org", user.Usuario().OrganizacionId));
            await using var r = await cmd.ExecuteReaderAsync();
            var lista = new List<object>();
            while (await r.ReadAsync())
            {
                lista.Add(new
                {
                    id = r.GetInt64(0),
                    nombre = r.GetString(1),
                    tipo = r.IsDBNull(2) ? null : r.GetString(2),
                    pais = r.GetString(3),
                    region = r.IsDBNull(4) ? null : r.GetString(4),
                });
            }
            return Results.Ok(lista);
        });

        lectura.MapGet("/periodos", async (ClaimsPrincipal user, NpgsqlDataSource ds) =>
        {
            await using var cmd = ds.Comando(
                "select id, anio, bloqueado from periodo_reporte where organizacion_id = @org order by anio desc",
                ("org", user.Usuario().OrganizacionId));
            await using var r = await cmd.ExecuteReaderAsync();
            var lista = new List<object>();
            while (await r.ReadAsync())
                lista.Add(new { id = r.GetInt64(0), anio = (int)r.GetInt16(1), bloqueado = r.GetBoolean(2) });
            return Results.Ok(lista);
        });

        lectura.MapGet("/categorias", async (NpgsqlDataSource ds) =>
        {
            await using var cmd = ds.Comando("select id, alcance::text, codigo, nombre from categoria_emision order by id");
            await using var r = await cmd.ExecuteReaderAsync();
            var lista = new List<object>();
            while (await r.ReadAsync())
                lista.Add(new { id = (int)r.GetInt16(0), alcance = r.GetString(1), codigo = r.GetString(2), nombre = r.GetString(3) });
            return Results.Ok(lista);
        });

        lectura.MapGet("/unidades-aplicables", async (int categoria, long instalacion, DateOnly fecha,
            ClaimsPrincipal user, NpgsqlDataSource ds) =>
        {
            string? region;
            await using (var cmd = ds.Comando(
                "select region from instalacion where id = @i and organizacion_id = @org",
                ("i", instalacion), ("org", user.Usuario().OrganizacionId)))
            {
                await using var r = await cmd.ExecuteReaderAsync();
                if (!await r.ReadAsync()) return Resp.Error(404, "no_existe", "La instalación no existe");
                region = r.IsDBNull(0) ? null : r.GetString(0);
            }

            var factores = await ServicioCalculo.CargarFactoresAsync(ds, user.Usuario().OrganizacionId);
            var resultado = MotorCalculo.UnidadesAplicables(factores, categoria, fecha, region);
            return Results.Ok(new
            {
                unidades = resultado.Unidades,
                motivo = resultado.Motivo?.ToString().ToLowerInvariant(),
                region,
            });
        });

        lectura.MapGet("/registros", async (long periodo, ClaimsPrincipal user, NpgsqlDataSource ds) =>
        {
            await using var cmd = ds.Comando(
                "select r.id, c.alcance::text, c.nombre, r.cantidad, r.unidad, r.referencia_doc, r.fecha_inicio, ce.kg_co2e, " +
                "r.instalacion_id, r.categoria_id, r.fecha_fin, r.estado::text, " +
                "(select count(*) from evidencia e where e.registro_id = r.id)::int " +
                "from registro_actividad r " +
                "join periodo_reporte p on p.id = r.periodo_id and p.organizacion_id = @org " +
                "join instalacion i on i.id = r.instalacion_id and i.organizacion_id = @org " +
                "join categoria_emision c on c.id = r.categoria_id " +
                "left join calculo_emision ce on ce.registro_id = r.id and ce.vigente " +
                "where r.periodo_id = @p order by r.id",
                ("p", periodo), ("org", user.Usuario().OrganizacionId));
            await using var r = await cmd.ExecuteReaderAsync();
            var lista = new List<object>();
            while (await r.ReadAsync())
            {
                lista.Add(new
                {
                    id = r.GetInt64(0),
                    alcance = r.GetString(1),
                    categoria = r.GetString(2),
                    cantidad = r.GetDecimal(3),
                    unidad = r.GetString(4),
                    referenciaDoc = r.IsDBNull(5) ? null : r.GetString(5),
                    fechaInicio = r.GetFieldValue<DateOnly>(6),
                    kgCo2e = r.IsDBNull(7) ? (decimal?)null : r.GetDecimal(7),
                    instalacionId = r.GetInt64(8),
                    categoriaId = (int)r.GetInt16(9),
                    fechaFin = r.GetFieldValue<DateOnly>(10),
                    estado = r.GetString(11),
                    evidencias = r.GetInt32(12),
                });
            }
            return Results.Ok(lista);
        });

        // Descarga del inventario de un período en Excel (xlsx) o PDF.
        lectura.MapGet("/periodos/{id:long}/exportar", async (long id, string? formato, ClaimsPrincipal user, NpgsqlDataSource ds) =>
        {
            if (!Formatos.TryParse(formato, out var f))
                return Resp.Error(400, "formato_invalido", "El formato debe ser xlsx o pdf.");
            var informe = await RepoInforme.CargarAsync(ds, user.Usuario().OrganizacionId, id);
            if (informe is null) return Resp.Error(404, "no_existe", "El período no existe");
            return Results.File(Formatos.Generar(informe, f), Formatos.TipoContenido(f), Formatos.NombreArchivo(informe, f));
        });

        escritura.MapPost("/registros", async (NuevoRegistro n, ClaimsPrincipal user, NpgsqlDataSource ds) =>
        {
            var u = user.Usuario();
            if (n.Cantidad <= 0 || n.FechaFin < n.FechaInicio || string.IsNullOrWhiteSpace(n.Unidad) || n.Unidad.Length > 20)
                return Resp.Error(400, "datos_invalidos", "Revisa la cantidad, la unidad y las fechas");
            var documento = ServicioRegistros.NormalizarDocumento(n.ReferenciaDoc);
            if (documento is { Length: > ServicioRegistros.LargoMaximoDocumento })
                return Resp.Error(400, "datos_invalidos",
                    $"El número de factura no puede superar los {ServicioRegistros.LargoMaximoDocumento} caracteres.");

            var pertenencia = await Pertenencia(ds, u.OrganizacionId, n.InstalacionId, n.PeriodoId, n.ProveedorId);
            if (!pertenencia.InstalacionOk || pertenencia.PeriodoBloqueado is null || !pertenencia.ProveedorOk)
                return Resp.Error(400, "datos_invalidos", "La instalación, el período o el proveedor no existen");
            if (pertenencia.PeriodoBloqueado == true)
                return Resp.Error(409, "periodo_bloqueado", "El período está bloqueado y no admite cambios");

            try
            {
                await using var conn = await ds.OpenConnectionAsync();
                await using var tx = await conn.BeginTransactionAsync();
                if (documento is not null
                    && await ServicioRegistros.BuscarDocumentoAsync(conn, tx, u.OrganizacionId, documento, null) is { } duplicado)
                    return Resp.Error(409, "documento_duplicado", ServicioRegistros.MensajeDocumentoDuplicado(duplicado));

                await using var cmd = conn.Comando(tx,
                    "insert into registro_actividad " +
                    "(instalacion_id, periodo_id, categoria_id, proveedor_id, fecha_inicio, fecha_fin, cantidad, unidad, referencia_doc, creado_por) " +
                    "values (@i, @p, @c, @pr, @fi, @ff, @q, @u, @d, @uid) returning id",
                    ("i", n.InstalacionId), ("p", n.PeriodoId), ("c", (short)n.CategoriaId), ("pr", n.ProveedorId),
                    ("fi", n.FechaInicio), ("ff", n.FechaFin), ("q", n.Cantidad), ("u", n.Unidad.Trim()),
                    ("d", documento), ("uid", u.Id));
                var id = (long)(await cmd.ExecuteScalarAsync())!;

                await using (var auditar = conn.Comando(tx,
                    "insert into log_auditoria (usuario_id, entidad, entidad_id, accion, antes, despues) " +
                    "select @u, 'registro_actividad', r.id, 'crear', null, to_jsonb(r) " +
                    "from registro_actividad r where r.id = @id",
                    ("u", u.Id), ("id", id)))
                {
                    await auditar.ExecuteNonQueryAsync();
                }

                await tx.CommitAsync();
                return Results.Created($"/api/v1/registros/{id}", new { id });
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return Resp.Error(409, "duplicado", "Ya existe un registro con esos datos");
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.CheckViolation)
            {
                return Resp.Error(400, "datos_invalidos", ex.MessageText);
            }
        });

        escritura.MapPut("/registros/{id:long}", async (long id, EdicionRegistro e, ClaimsPrincipal user, NpgsqlDataSource ds) =>
        {
            if (e.Cantidad <= 0 || e.FechaFin < e.FechaInicio || string.IsNullOrWhiteSpace(e.Unidad) || e.Unidad.Length > 20)
                return Resp.Error(400, "datos_invalidos", "Revisa la cantidad, la unidad y las fechas");

            var documento = ServicioRegistros.NormalizarDocumento(e.ReferenciaDoc);
            if (documento is { Length: > ServicioRegistros.LargoMaximoDocumento })
                return Resp.Error(400, "datos_invalidos",
                    $"El número de factura no puede superar los {ServicioRegistros.LargoMaximoDocumento} caracteres.");

            var u = user.Usuario();
            try
            {
                var (resultado, duplicado) = await ServicioRegistros.EditarAsync(ds, u.OrganizacionId, u.Id, id,
                    e with { Unidad = e.Unidad.Trim(), ReferenciaDoc = documento });
                return resultado switch
                {
                    ResultadoEdicion.DocumentoDuplicado =>
                        Resp.Error(409, "documento_duplicado", ServicioRegistros.MensajeDocumentoDuplicado(duplicado!)),
                    ResultadoEdicion.Actualizado => Results.NoContent(),
                    ResultadoEdicion.NoExiste => Resp.Error(404, "no_existe", "El registro no existe"),
                    ResultadoEdicion.PeriodoBloqueado => Resp.Error(409, "periodo_bloqueado", "El período está bloqueado y no admite cambios"),
                    ResultadoEdicion.InstalacionInvalida => Resp.Error(400, "datos_invalidos", "La instalación no existe"),
                    _ => Resp.Error(409, "estado_no_editable", "Solo se pueden editar registros en borrador o revisados"),
                };
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return Resp.Error(409, "duplicado", "Ya existe un registro con esos datos");
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.CheckViolation)
            {
                return Resp.Error(400, "datos_invalidos", ex.MessageText);
            }
        });

        escritura.MapDelete("/registros/{id:long}", async (long id, ClaimsPrincipal user, NpgsqlDataSource ds) =>
        {
            var u = user.Usuario();
            var (resultado, kg) = await ServicioRegistros.EliminarAsync(ds, u.OrganizacionId, u.Id, id);
            return resultado switch
            {
                ResultadoEliminacion.Eliminado => Results.Ok(new { kgDescontados = kg }),
                ResultadoEliminacion.NoExiste => Resp.Error(404, "no_existe", "El registro no existe"),
                ResultadoEliminacion.PeriodoBloqueado => Resp.Error(409, "periodo_bloqueado", "El período está cerrado y no admite cambios"),
                ResultadoEliminacion.TieneEvidencia => Resp.Error(409, "tiene_evidencia", "El registro tiene evidencias adjuntas y no se puede eliminar"),
                _ => Resp.Error(409, "estado_no_editable", "Solo se pueden eliminar registros en borrador o revisados"),
            };
        });

        escritura.MapPost("/periodos/{id:long}/calcular", async (long id, ClaimsPrincipal user, NpgsqlDataSource ds) =>
        {
            await using var cmd = ds.Comando(
                "select bloqueado from periodo_reporte where id = @id and organizacion_id = @org",
                ("id", id), ("org", user.Usuario().OrganizacionId));
            var bloqueado = await cmd.ExecuteScalarAsync();
            if (bloqueado is null) return Resp.Error(404, "no_existe", "El período no existe");
            if ((bool)bloqueado) return Resp.Error(409, "periodo_bloqueado", "El período está bloqueado y no admite cambios");
            var u = user.Usuario();
            return Results.Ok(await ServicioCalculo.CalcularPeriodoAsync(ds, id, u.OrganizacionId, u.Id));
        });
    }

    private const int AnioMinimoPeriodo = 1990;

    public sealed record NuevoPeriodo(int? Anio);

    public sealed record DatosTransicion(string? Estado, string? Motivo);
    public sealed record DatosTransicionLote(List<long>? Ids, string? Estado, string? Motivo);

    public const int MaximoTransicionLote = 500;

    private static (string Estado, string? Motivo) Normalizar(string? estado, string? motivo) =>
        (estado?.Trim().ToLowerInvariant() ?? "", string.IsNullOrWhiteSpace(motivo) ? null : motivo.Trim());

    private static IResult? ErrorDeMotivo(string estado, string? motivo) => ReglasRevision.ValidarMotivo(estado, motivo) switch
    {
        ErrorMotivo.Requerido => Resp.Error(400, "motivo_requerido", "Indica el motivo para devolver el registro a borrador."),
        ErrorMotivo.MuyLargo => Resp.Error(400, "datos_invalidos",
            $"El motivo no puede superar los {ReglasRevision.LargoMaximoMotivo} caracteres."),
        _ => null,
    };

    private sealed record ResultadoPertenencia(bool InstalacionOk, bool? PeriodoBloqueado, bool ProveedorOk);

    // Comprueba que instalación, período y proveedor (si viene) sean de la organización.
    private static async Task<ResultadoPertenencia> Pertenencia(NpgsqlDataSource ds, long org, long instalacionId,
        long periodoId, long? proveedorId)
    {
        await using var cmd = ds.Comando(
            "select exists(select 1 from instalacion where id = @i and organizacion_id = @o), " +
            "(select bloqueado from periodo_reporte where id = @p and organizacion_id = @o), " +
            "(@pr::bigint is null or exists(select 1 from proveedor where id = @pr::bigint and organizacion_id = @o))",
            ("i", instalacionId), ("p", periodoId), ("o", org), ("pr", proveedorId));
        await using var r = await cmd.ExecuteReaderAsync();
        await r.ReadAsync();
        return new ResultadoPertenencia(
            r.GetBoolean(0), r.IsDBNull(1) ? null : r.GetBoolean(1), r.GetBoolean(2));
    }
}
