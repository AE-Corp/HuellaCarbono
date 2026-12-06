using System.Security.Claims;
using System.Text.Json;
using HuellaCarbono.Api.Datos;
using HuellaCarbono.Api.Facturas;
using HuellaCarbono.Api.Importacion;
using HuellaCarbono.Api.Seguridad;
using Npgsql;

namespace HuellaCarbono.Api.Endpoints;

public sealed record DatosReglaProveedor(string? RutEmisor, string? Nombre, string? ItemContiene, int? CategoriaId,
    string? Unidad, long? InstalacionId);
public sealed record DatosReglaInstalacion(string? Campo, string? Valor, string? RutEmisor, long? InstalacionId);
public sealed record DatosProbarFactura(string? Archivo, string? ContenidoBase64);

// Reglas para convertir facturas en registros (solo administradores) y prueba con un XML, sin guardar nada.
public static class ReglasEndpoints
{
    private const string EntidadProveedor = "regla_proveedor";
    private const string EntidadInstalacion = "regla_instalacion";

    public static void MapReglas(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/reglas").RequireAuthorization("Admin");
        g.MapGet("", Listar);
        g.MapPost("/proveedores", (DatosReglaProveedor d, ClaimsPrincipal u, NpgsqlDataSource ds) => GuardarProveedor(null, d, u, ds)).AddEndpointFilter<ReintentarFacturasFiltro>();
        g.MapPut("/proveedores/{id:long}", (long id, DatosReglaProveedor d, ClaimsPrincipal u, NpgsqlDataSource ds) => GuardarProveedor(id, d, u, ds)).AddEndpointFilter<ReintentarFacturasFiltro>();
        g.MapDelete("/proveedores/{id:long}", (long id, ClaimsPrincipal u, NpgsqlDataSource ds) =>
            Eliminar("regla_proveedor", EntidadProveedor, id, u, ds)).AddEndpointFilter<ReintentarFacturasFiltro>();
        g.MapPost("/instalaciones", (DatosReglaInstalacion d, ClaimsPrincipal u, NpgsqlDataSource ds) => GuardarInstalacion(null, d, u, ds)).AddEndpointFilter<ReintentarFacturasFiltro>();
        g.MapPut("/instalaciones/{id:long}", (long id, DatosReglaInstalacion d, ClaimsPrincipal u, NpgsqlDataSource ds) => GuardarInstalacion(id, d, u, ds)).AddEndpointFilter<ReintentarFacturasFiltro>();
        g.MapDelete("/instalaciones/{id:long}", (long id, ClaimsPrincipal u, NpgsqlDataSource ds) =>
            Eliminar("regla_instalacion", EntidadInstalacion, id, u, ds)).AddEndpointFilter<ReintentarFacturasFiltro>();
        g.MapPost("/probar", Probar);
    }

    private static async Task<IResult> Listar(ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var org = user.Usuario().OrganizacionId;
        var proveedores = new List<object>();
        await using (var cmd = ds.Comando(
            "select r.id, r.rut_emisor, r.nombre, r.item_contiene, r.categoria_id, c.nombre, r.unidad, r.instalacion_id, i.nombre " +
            "from regla_proveedor r join categoria_emision c on c.id = r.categoria_id " +
            "left join instalacion i on i.id = r.instalacion_id " +
            "where r.organizacion_id = @o order by coalesce(r.nombre, r.rut_emisor), r.rut_emisor, r.item_contiene", ("o", org)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                proveedores.Add(new
                {
                    id = r.GetInt64(0),
                    rutEmisor = r.GetString(1),
                    nombre = r.IsDBNull(2) ? null : r.GetString(2),
                    itemContiene = r.GetString(3),
                    categoriaId = (int)r.GetInt16(4),
                    categoria = r.GetString(5),
                    unidad = r.IsDBNull(6) ? null : r.GetString(6),
                    instalacionId = r.IsDBNull(7) ? (long?)null : r.GetInt64(7),
                    instalacion = r.IsDBNull(8) ? null : r.GetString(8),
                });
        }

        var instalaciones = new List<object>();
        await using (var cmd = ds.Comando(
            "select r.id, r.campo, r.valor, r.rut_emisor, r.instalacion_id, i.nombre, " +
            "(select p.nombre from regla_proveedor p where p.organizacion_id = r.organizacion_id and p.rut_emisor = r.rut_emisor " +
            " and p.nombre is not null order by p.id limit 1) " +
            "from regla_instalacion r join instalacion i on i.id = r.instalacion_id " +
            "where r.organizacion_id = @o order by r.campo, r.valor", ("o", org)))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                instalaciones.Add(new
                {
                    id = r.GetInt64(0),
                    campo = r.GetString(1),
                    valor = r.GetString(2),
                    rutEmisor = r.GetString(3) is { Length: > 0 } rut ? rut : null,
                    instalacionId = r.GetInt64(4),
                    instalacion = r.GetString(5),
                    proveedor = r.IsDBNull(6) ? null : r.GetString(6),
                });
        }
        return Results.Ok(new { proveedores, instalaciones });
    }

    private static async Task<IResult> GuardarProveedor(long? id, DatosReglaProveedor d, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        var rut = Rut.Normalizar(d.RutEmisor);
        if (rut is null) return Resp.Error(400, "datos_invalidos", "Ingresa un RUT válido, por ejemplo 76111111-6.");
        var nombre = string.IsNullOrWhiteSpace(d.Nombre) ? null : d.Nombre.Trim();
        if (nombre is { Length: > 120 }) return Resp.Error(400, "datos_invalidos", "El nombre no puede superar los 120 caracteres.");
        var item = TextoNormalizado.De(d.ItemContiene);
        if (item.Length > 100) return Resp.Error(400, "datos_invalidos", "El texto del ítem no puede superar los 100 caracteres.");
        if (d.CategoriaId is not { } categoria) return Resp.Error(400, "datos_invalidos", "Elige una categoría.");
        string? unidad = null;
        if (!string.IsNullOrWhiteSpace(d.Unidad) && (unidad = Unidades.Normalizar(d.Unidad)) is null)
            return Resp.Error(400, "datos_invalidos", $"La unidad «{d.Unidad}» no se reconoce. Usa, por ejemplo: kwh, l, m3, gal o kg.");

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var cmd = conn.Comando(tx, "select exists(select 1 from categoria_emision where id = @c)", ("c", categoria)))
            if (!(bool)(await cmd.ExecuteScalarAsync())!) return Resp.Error(400, "datos_invalidos", "La categoría no existe.");
        if (d.InstalacionId is { } inst && !await InstalacionDeLaOrganizacionAsync(conn, tx, inst, u.OrganizacionId))
            return Resp.Error(400, "datos_invalidos", "La instalación no existe.");

        var despues = JsonSerializer.Serialize(new
        {
            rut_emisor = rut, nombre, item_contiene = item, categoria_id = categoria, unidad, instalacion_id = d.InstalacionId,
        });
        try
        {
            if (id is null)
            {
                long nuevo;
                await using (var cmd = conn.Comando(tx,
                    "insert into regla_proveedor (organizacion_id, rut_emisor, nombre, item_contiene, categoria_id, unidad, instalacion_id, creado_por) " +
                    "values (@o, @r, @n, @i, @c, @u, @inst, @por) returning id",
                    ("o", u.OrganizacionId), ("r", rut), ("n", nombre), ("i", item), ("c", (short)categoria), ("u", unidad),
                    ("inst", d.InstalacionId), ("por", u.Id)))
                    nuevo = (long)(await cmd.ExecuteScalarAsync())!;
                await Db.AuditarAsync(conn, tx, u.Id, EntidadProveedor, nuevo, "crear", null, despues);
                await tx.CommitAsync();
                return Results.Created($"/api/v1/reglas/proveedores/{nuevo}", new { id = nuevo });
            }

            string? antes;
            await using (var cmd = conn.Comando(tx,
                "select (to_jsonb(r) - 'organizacion_id' - 'creado_por' - 'creado_en' - 'id')::text from regla_proveedor r " +
                "where id = @id and organizacion_id = @o for update", ("id", id), ("o", u.OrganizacionId)))
                antes = (string?)await cmd.ExecuteScalarAsync();
            if (antes is null) return NoExiste();
            await using (var cmd = conn.Comando(tx,
                "update regla_proveedor set rut_emisor = @r, nombre = @n, item_contiene = @i, categoria_id = @c, unidad = @u, " +
                "instalacion_id = @inst where id = @id",
                ("r", rut), ("n", nombre), ("i", item), ("c", (short)categoria), ("u", unidad), ("inst", d.InstalacionId), ("id", id)))
                await cmd.ExecuteNonQueryAsync();
            await Db.AuditarAsync(conn, tx, u.Id, EntidadProveedor, id.Value, "editar", antes, despues);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Resp.Error(409, "regla_duplicada", item.Length == 0
                ? "Ya hay una regla para ese proveedor que aplica a cualquier ítem."
                : $"Ya hay una regla para ese proveedor con el ítem «{item}».");
        }
    }

    private static async Task<IResult> GuardarInstalacion(long? id, DatosReglaInstalacion d, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        if (d.Campo is null || !CamposRegla.Todos.Contains(d.Campo))
            return Resp.Error(400, "datos_invalidos", "Elige cómo se reconoce la instalación: N.º de cliente, texto en la dirección o texto en el ítem.");
        var valor = d.Campo == CamposRegla.CodigoCliente ? TextoNormalizado.Codigo(d.Valor) : TextoNormalizado.De(d.Valor);
        if (valor.Length is < 1 or > 100)
            return Resp.Error(400, "datos_invalidos", "El valor debe tener entre 1 y 100 caracteres.");
        if (d.Campo != CamposRegla.CodigoCliente && valor.Length < 3)
            return Resp.Error(400, "datos_invalidos", "El texto debe tener al menos 3 caracteres para no coincidir con cualquier factura.");
        var rut = "";
        if (!string.IsNullOrWhiteSpace(d.RutEmisor) && (rut = Rut.Normalizar(d.RutEmisor) ?? "") == "")
            return Resp.Error(400, "datos_invalidos", "El RUT del proveedor no es válido.");
        if (d.InstalacionId is not { } instalacion) return Resp.Error(400, "datos_invalidos", "Elige una instalación.");

        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (!await InstalacionDeLaOrganizacionAsync(conn, tx, instalacion, u.OrganizacionId))
            return Resp.Error(400, "datos_invalidos", "La instalación no existe.");

        var despues = JsonSerializer.Serialize(new { campo = d.Campo, valor, rut_emisor = rut, instalacion_id = instalacion });
        try
        {
            if (id is null)
            {
                long nuevo;
                await using (var cmd = conn.Comando(tx,
                    "insert into regla_instalacion (organizacion_id, campo, valor, rut_emisor, instalacion_id, creado_por) " +
                    "values (@o, @c, @v, @r, @i, @por) returning id",
                    ("o", u.OrganizacionId), ("c", d.Campo), ("v", valor), ("r", rut), ("i", instalacion), ("por", u.Id)))
                    nuevo = (long)(await cmd.ExecuteScalarAsync())!;
                await Db.AuditarAsync(conn, tx, u.Id, EntidadInstalacion, nuevo, "crear", null, despues);
                await tx.CommitAsync();
                return Results.Created($"/api/v1/reglas/instalaciones/{nuevo}", new { id = nuevo });
            }

            string? antes;
            await using (var cmd = conn.Comando(tx,
                "select (to_jsonb(r) - 'organizacion_id' - 'creado_por' - 'creado_en' - 'id')::text from regla_instalacion r " +
                "where id = @id and organizacion_id = @o for update", ("id", id), ("o", u.OrganizacionId)))
                antes = (string?)await cmd.ExecuteScalarAsync();
            if (antes is null) return NoExiste();
            await using (var cmd = conn.Comando(tx,
                "update regla_instalacion set campo = @c, valor = @v, rut_emisor = @r, instalacion_id = @i where id = @id",
                ("c", d.Campo), ("v", valor), ("r", rut), ("i", instalacion), ("id", id)))
                await cmd.ExecuteNonQueryAsync();
            await Db.AuditarAsync(conn, tx, u.Id, EntidadInstalacion, id.Value, "editar", antes, despues);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Resp.Error(409, "regla_duplicada", "Ya hay una regla de instalación con ese criterio, valor y proveedor.");
        }
    }

    // tabla y entidad vienen de constantes de este archivo, nunca del usuario.
    private static async Task<IResult> Eliminar(string tabla, string entidad, long id, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        var u = user.Usuario();
        await using var conn = await ds.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        string? antes;
        await using (var cmd = conn.Comando(tx,
            $"delete from {tabla} r where id = @id and organizacion_id = @o " +
            "returning (to_jsonb(r) - 'organizacion_id' - 'creado_por' - 'creado_en' - 'id')::text",
            ("id", id), ("o", u.OrganizacionId)))
            antes = (string?)await cmd.ExecuteScalarAsync();
        if (antes is null) return NoExiste();
        await Db.AuditarAsync(conn, tx, u.Id, entidad, id, "eliminar", antes, null);
        await tx.CommitAsync();
        return Results.NoContent();
    }

    // Lee el XML y aplica las reglas actuales, sin guardar nada.
    private static async Task<IResult> Probar(DatosProbarFactura d, ClaimsPrincipal user, NpgsqlDataSource ds)
    {
        if (string.IsNullOrWhiteSpace(d.ContenidoBase64))
            return Resp.Error(400, "datos_invalidos", "Elige un archivo XML.");
        if (d.ContenidoBase64.Length > LectorDte.TamanoMaximo / 3 * 4 + 4)
            return Resp.Error(400, "archivo_grande", "El archivo supera los 2 MB.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(d.ContenidoBase64); }
        catch (FormatException) { return Resp.Error(400, "archivo_invalido", "El archivo no llegó completo. Vuelve a cargarlo."); }

        return Results.Ok(await ProbarAsync(ds, user.Usuario().OrganizacionId, bytes));
    }

    // Lee el XML y aplica las reglas actuales sin guardar nada. También lo usa el panel de entregas para explicar
    // qué le falta a una factura recibida.
    internal static async Task<object> ProbarAsync(NpgsqlDataSource ds, long org, byte[] bytes)
    {
        var lectura = LectorDte.Leer(bytes);
        var contexto = await RepoReglas.CargarContextoAsync(ds, org);
        var categorias = new Dictionary<int, string>();
        await using (var cmd = ds.Comando("select id, nombre from categoria_emision"))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) categorias[r.GetInt16(0)] = r.GetString(1);
        }

        var documentos = lectura.Documentos.Select(doc =>
        {
            // Una nota no crea registros propios: se aplica a la factura que corrige al procesarla.
            var referida = AplicacionNotas.Referida(doc);
            var esNota = AplicacionNotas.EsNota(doc);
            var a = esNota ? new ResultadoAsignacion([], [], []) : MotorAsignacion.Asignar(doc, contexto);
            return new
            {
                indice = doc.Indice,
                clave = doc.Clave,
                tipo = doc.Tipo,
                nombreTipo = doc.NombreTipo,
                folio = doc.Folio,
                fechaEmision = doc.FechaEmision,
                periodoDesde = doc.PeriodoDesde,
                periodoHasta = doc.PeriodoHasta,
                emisor = new { rut = doc.Emisor.Rut, razonSocial = doc.Emisor.RazonSocial },
                receptor = new
                {
                    rut = doc.Receptor.Rut, razonSocial = doc.Receptor.RazonSocial,
                    codigoInterno = doc.Receptor.CodigoInterno, direccion = doc.Receptor.Direccion,
                },
                items = doc.Items.Select(i => new
                {
                    linea = i.Linea, nombre = i.Nombre, descripcion = i.Descripcion, cantidad = i.Cantidad,
                    unidadOriginal = i.UnidadOriginal, unidad = i.Unidad,
                }),
                registros = a.Registros.Select(r => new
                {
                    categoriaId = r.CategoriaId,
                    categoria = categorias.GetValueOrDefault(r.CategoriaId),
                    instalacionId = r.InstalacionId,
                    instalacion = contexto.Instalaciones.First(i => i.Id == r.InstalacionId).Nombre,
                    cantidad = r.Cantidad, unidad = r.Unidad, fechaInicio = r.FechaInicio, fechaFin = r.FechaFin,
                    lineas = r.Lineas, documento = r.Documento, origenInstalacion = r.OrigenInstalacion,
                }),
                pendientes = a.Pendientes.Select(p => new { codigo = p.Codigo, mensaje = p.Mensaje, linea = p.Linea, item = p.Item }),
                ignorados = a.Ignorados.Select(i => new { linea = i.Linea, nombre = i.Nombre }),
                nota = !esNota ? null : new
                {
                    corrige = referida?.Clave,
                    codigoReferencia = referida?.Codigo,
                    efecto = referida is null ? "No indica qué factura corrige: hay que ajustar el registro a mano."
                        : referida.Value.Codigo == AplicacionNotas.Anula ? $"Anula el documento {referida.Value.Clave}: sus registros se eliminan."
                        : referida.Value.Codigo == AplicacionNotas.CorrigeTexto ? $"Corrige solo texto del documento {referida.Value.Clave}: no cambia el consumo."
                        : $"{(doc.EsNotaDeCredito ? "Resta" : "Suma")} las cantidades de sus ítems a los registros del documento {referida.Value.Clave}.",
                },
            };
        });
        return new
        {
            documentos = documentos.ToList(),
            errores = lectura.Errores.Select(e => new { codigo = e.Codigo, mensaje = e.Mensaje, indice = e.Indice, campo = e.Campo }),
        };
    }

    private static async Task<bool> InstalacionDeLaOrganizacionAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long id, long org)
    {
        await using var cmd = conn.Comando(tx,
            "select exists(select 1 from instalacion where id = @i and organizacion_id = @o)", ("i", id), ("o", org));
        return (bool)(await cmd.ExecuteScalarAsync())!;
    }

    private static IResult NoExiste() => Resp.Error(404, "no_existe", "La regla no existe.");
}
