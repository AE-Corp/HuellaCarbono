using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HuellaCarbono.Api.Facturas;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HuellaCarbono.Api.Integracion;

// SPEC-conexion-lectura.md: Huella lee la base del cliente. La «base del cliente» es una base temporal en el mismo
// PostgreSQL de pruebas, con la vista huella_facturas.
[Collection(ColeccionApi.Nombre)]
public class ConexionLecturaTests(ApiConBaseDePrueba api)
{
    private const string Electricidad = "76111111-6/33/1001";

    private static byte[] Muestra(string nombre) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Muestras", "dte", nombre));

    private object Acceso(string baseDatos, string? clave = null, string vista = "huella_facturas") => new
    {
        host = api.DatosServidor.Host,
        puerto = api.DatosServidor.Port,
        baseDatos,
        usuario = api.DatosServidor.Username,
        clave = clave ?? api.DatosServidor.Password,
        vista,
        intervaloMinutos = 60,
    };

    private async Task AgregarAsync(string fuente, string rut, int tipo, long folio, byte[] xml)
    {
        await using var conn = await api.FuenteAsync(fuente);
        await using var cmd = new NpgsqlCommand("insert into factura (rut_emisor, tipo_dte, folio, xml) values (@r, @t, @f, @x)", conn);
        cmd.Parameters.AddWithValue("r", rut);
        cmd.Parameters.AddWithValue("t", tipo);
        cmd.Parameters.AddWithValue("f", folio);
        cmd.Parameters.AddWithValue("x", xml);
        await cmd.ExecuteNonQueryAsync();
    }

    // Cuenta nueva en una instancia de la API con otra configuración.
    private static async Task<HttpClient> CuentaEnAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> f)
    {
        var admin = f.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = true });
        admin.DefaultRequestHeaders.Add("X-Requested-With", "huella-web");
        (await admin.PostAsJsonAsync("/api/v1/auth/registro", new
        {
            organizacion = "Org " + Guid.NewGuid().ToString("N")[..6], pais = "CL", nombre = "Admin",
            email = $"admin-{Guid.NewGuid():N}@prueba.test", clave = ApiConBaseDePrueba.Clave,
        })).EnsureSuccessStatusCode();
        return admin;
    }

    private async Task<(HttpClient Admin, long Id, string Fuente)> CrearAsync(HttpClient? enOtra = null)
    {
        var fuente = await api.CrearFuenteAsync();
        await AgregarAsync(fuente, "76111111-6", 33, 1001, Muestra("factura-electricidad.xml"));
        await AgregarAsync(fuente, "76.333.333-7", 33, 2002, Muestra("factura-combustible-sin-namespace.xml"));   // RUT con puntos
        var admin = enOtra ?? await api.CuentaNuevaAsync();
        var r = await admin.PostAsJsonAsync("/api/v1/conexiones",
            new { nombre = "BD " + Guid.NewGuid().ToString("N")[..6], tipo = "lectura", lectura = Acceso(fuente) });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var creada = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(creada.TryGetProperty("llave", out _));
        return (admin, creada.GetProperty("id").GetInt64(), fuente);
    }

    private ServicioLectura Lector => api.Services.GetRequiredService<ServicioLectura>();

    // Fuerza que la conexión toque leer ahora y ejecuta el lector como lo haría el servicio en segundo plano.
    private async Task LeerAhoraAsync(long id)
    {
        await using (var conn = await api.ConexionAsync())
        await using (var cmd = new NpgsqlCommand("update conexion_lectura set siguiente_lectura_en = now() where conexion_id = @c", conn))
        {
            cmd.Parameters.AddWithValue("c", id);
            await cmd.ExecuteNonQueryAsync();
        }
        await Lector.ProcesarPendientesAsync(CancellationToken.None);
    }

    private static async Task<JsonElement> EstadoAsync(HttpClient admin, long id) =>
        await admin.GetFromJsonAsync<JsonElement>($"/api/v1/conexiones/{id}/estado");

    private async Task<JsonElement> ProbarAsync(HttpClient admin, object datos)
    {
        var r = await admin.PostAsJsonAsync("/api/v1/conexiones/probar-lectura", datos);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task ProbarInformaCadaProblemaSinGuardarNada()
    {
        var admin = await api.CuentaNuevaAsync();
        var fuente = await api.CrearFuenteAsync();
        await AgregarAsync(fuente, "76111111-6", 33, 1001, Muestra("factura-electricidad.xml"));

        var ok = await ProbarAsync(admin, Acceso(fuente));
        Assert.True(ok.GetProperty("ok").GetBoolean());
        Assert.Equal(1, ok.GetProperty("documentos").GetInt64());

        static string Codigo(JsonElement e) => e.GetProperty("error").GetProperty("codigo").GetString()!;
        Assert.Equal("credenciales", Codigo(await ProbarAsync(admin, Acceso(fuente, clave: "otra-clave"))));
        Assert.Equal("sin_vista", Codigo(await ProbarAsync(admin, Acceso(fuente, vista: "no_existe"))));
        Assert.Equal("no_conecta", Codigo(await ProbarAsync(admin, Acceso("base_que_no_existe"))));

        await using (var conn = await api.FuenteAsync(fuente))
        await using (var cmd = new NpgsqlCommand("""
            create view sin_columna as select rut_emisor, tipo_dte, folio, xml from factura;
            create view xml_texto as select rut_emisor, tipo_dte, folio, convert_from(xml, 'LATIN1') as xml, actualizada_en from factura;
            create table escrita (n int);
            create function escribir() returns int language sql volatile as 'insert into escrita values (1) returning n';
            create view que_escribe as select rut_emisor, tipo_dte, folio, xml, actualizada_en, escribir() as e from factura;
            """, conn))
            await cmd.ExecuteNonQueryAsync();
        Assert.Equal("columnas_faltantes", Codigo(await ProbarAsync(admin, Acceso(fuente, vista: "sin_columna"))));
        Assert.Equal("columnas_invalidas", Codigo(await ProbarAsync(admin, Acceso(fuente, vista: "xml_texto"))));
        // Huella solo lee: una vista que intenta escribir falla y no deja nada escrito.
        Assert.Equal("solo_lectura", Codigo(await ProbarAsync(admin, Acceso(fuente, vista: "que_escribe"))));
        await using (var conn = await api.FuenteAsync(fuente))
        await using (var cmd = new NpgsqlCommand("select count(*) from escrita", conn))
            Assert.Equal(0L, await cmd.ExecuteScalarAsync());

        // Un nombre de vista que no es un identificador simple ni siquiera se intenta.
        var inyeccion = await admin.PostAsJsonAsync("/api/v1/conexiones/probar-lectura", Acceso(fuente, vista: "factura; drop table factura"));
        Assert.Equal(HttpStatusCode.BadRequest, inyeccion.StatusCode);
    }

    [Fact]
    public async Task LaContrasenaNoSeDevuelveNiSeGuardaEnClaro()
    {
        var (admin, id, _) = await CrearAsync();
        var clave = api.DatosServidor.Password!;

        var lista = await admin.GetStringAsync("/api/v1/conexiones");
        var estado = await admin.GetStringAsync($"/api/v1/conexiones/{id}/estado");
        var historial = await admin.GetStringAsync($"/api/v1/auditoria?entidad=conexion&id={id}");
        foreach (var texto in new[] { lista, estado, historial })
            Assert.DoesNotContain($"\"{clave}\"", texto);

        await using var conn = await api.ConexionAsync();
        await using var cmd = new NpgsqlCommand("select clave_cifrada from conexion_lectura where conexion_id = @c", conn);
        cmd.Parameters.AddWithValue("c", id);
        var cifrada = (string)(await cmd.ExecuteScalarAsync())!;
        Assert.NotEqual(clave, cifrada);
        Assert.DoesNotContain(clave, cifrada);
        Assert.Equal(clave, Lector.Descifrar(cifrada));

        var c = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/conexiones"))[0];
        Assert.Equal("lectura", c.GetProperty("tipo").GetString());
        Assert.Equal("nunca", c.GetProperty("estadoConexion").GetString());
        Assert.Equal(JsonValueKind.Null, c.GetProperty("prefijo").ValueKind);
        Assert.Equal("huella_facturas", c.GetProperty("lectura").GetProperty("vista").GetString());
    }

    [Fact]
    public async Task LeeTodoYLuegoSoloLoNuevoOModificado()
    {
        var (admin, id, fuente) = await CrearAsync();

        await LeerAhoraAsync(id);
        var estado = await EstadoAsync(admin, id);
        Assert.Equal("conectada", estado.GetProperty("estadoConexion").GetString());
        var s = estado.GetProperty("sincronizacion");
        Assert.Equal("sincronizada", s.GetProperty("estado").GetString());
        Assert.Equal(2, s.GetProperty("alDia").GetInt32());
        Assert.Equal(2, estado.GetProperty("entregas").GetProperty("total").GetInt64());
        Assert.StartsWith("2 nuevas, 0 actualizadas", estado.GetProperty("lectura").GetProperty("ultimoResultado").GetString());
        Assert.NotNull(estado.GetProperty("ultimoUso").GetString());

        // Una lectura sin cambios no trae nada.
        await LeerAhoraAsync(id);
        Assert.Equal(2, (await EstadoAsync(admin, id)).GetProperty("entregas").GetProperty("total").GetInt64());

        // La fuente modifica una factura y agrega otra.
        await using (var conn = await api.FuenteAsync(fuente))
        await using (var cmd = new NpgsqlCommand(
            "update factura set xml = convert_to(replace(convert_from(xml, 'LATIN1'), '<QtyItem>', '<QtyItem>1'), 'LATIN1') where folio = 1001", conn))
            await cmd.ExecuteNonQueryAsync();
        await AgregarAsync(fuente, "76111111-6", 61, 55, Muestra("nota-credito.xml"));

        await LeerAhoraAsync(id);
        estado = await EstadoAsync(admin, id);
        Assert.StartsWith("1 nuevas, 1 actualizadas", estado.GetProperty("lectura").GetProperty("ultimoResultado").GetString());
        Assert.Equal(4, estado.GetProperty("entregas").GetProperty("total").GetInt64());
        Assert.Equal(3, estado.GetProperty("sincronizacion").GetProperty("alDia").GetInt32());
        Assert.Equal("sincronizada", estado.GetProperty("sincronizacion").GetProperty("estado").GetString());
    }

    [Fact]
    public async Task ElBotonSincronizarLoHaceHuellaSinAgente()
    {
        var (admin, id, _) = await CrearAsync();
        await LeerAhoraAsync(id);

        // Aunque no toque por horario, una solicitud pendiente se atiende.
        var r = await admin.PostAsync($"/api/v1/conexiones/{id}/sincronizar", null);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal(1, await Lector.ProcesarPendientesAsync(CancellationToken.None));

        var solicitud = (await EstadoAsync(admin, id)).GetProperty("ultimaSolicitud");
        Assert.Equal("completada", solicitud.GetProperty("estado").GetString());
        Assert.Contains("2 de 2 al día", solicitud.GetProperty("mensaje").GetString());
    }

    [Fact]
    public async Task UnErrorDeLecturaQuedaVisibleYSeCorrigeEditandoElAcceso()
    {
        var (admin, id, fuente) = await CrearAsync();

        // La vista desaparece en la fuente.
        await using (var conn = await api.FuenteAsync(fuente))
        await using (var cmd = new NpgsqlCommand("alter view huella_facturas rename to otra_vista", conn))
            await cmd.ExecuteNonQueryAsync();
        await LeerAhoraAsync(id);

        var estado = await EstadoAsync(admin, id);
        Assert.Equal("error", estado.GetProperty("estadoConexion").GetString());
        Assert.Contains("No existe la vista", estado.GetProperty("lectura").GetProperty("ultimoError").GetString());

        // Editar con un dato malo no guarda; con el correcto (clave vacía = se mantiene) sí.
        var mala = await admin.PutAsJsonAsync($"/api/v1/conexiones/{id}/lectura", new { vista = "tampoco_existe" });
        Assert.Equal(HttpStatusCode.BadRequest, mala.StatusCode);
        var buena = await admin.PutAsJsonAsync($"/api/v1/conexiones/{id}/lectura", new { vista = "otra_vista", intervaloMinutos = 30 });
        Assert.Equal(HttpStatusCode.OK, buena.StatusCode);

        await Lector.ProcesarPendientesAsync(CancellationToken.None);   // editar deja la lectura para ahora
        estado = await EstadoAsync(admin, id);
        Assert.Equal("conectada", estado.GetProperty("estadoConexion").GetString());
        Assert.Equal(30, estado.GetProperty("lectura").GetProperty("intervaloMinutos").GetInt32());

        var historial = await admin.GetStringAsync($"/api/v1/auditoria?entidad=conexion&id={id}");
        Assert.Contains("claveCambiada", historial);
    }

    [Fact]
    public async Task ContinuaEnLaSiguienteLecturaSiHayMasQueElMaximo()
    {
        // La conexión se crea y se lee en la misma instancia (la contraseña se cifra con sus llaves).
        await using var limitado = api.WithWebHostBuilder(b => b.UseSetting("Lectura:MaximoPorLectura", "1"));
        var lector = limitado.Services.GetRequiredService<ServicioLectura>();
        var (admin, id, _) = await CrearAsync(await CuentaEnAsync(limitado));

        await lector.ProcesarPendientesAsync(CancellationToken.None);
        var estado = await EstadoAsync(admin, id);
        Assert.Contains("quedan 1 para la próxima lectura", estado.GetProperty("lectura").GetProperty("ultimoResultado").GetString());
        Assert.Equal(1, estado.GetProperty("sincronizacion").GetProperty("faltan").GetInt32());

        // La siguiente lectura trae lo que quedó.
        await using (var conn = await api.ConexionAsync())
        await using (var cmd = new NpgsqlCommand("update conexion_lectura set siguiente_lectura_en = now() where conexion_id = @c", conn))
        {
            cmd.Parameters.AddWithValue("c", id);
            await cmd.ExecuteNonQueryAsync();
        }
        await lector.ProcesarPendientesAsync(CancellationToken.None);
        Assert.Equal("sincronizada", (await EstadoAsync(admin, id)).GetProperty("sincronizacion").GetProperty("estado").GetString());
    }

    [Fact]
    public async Task EnProduccionNoSePuedeLeerUnaRedPrivada()
    {
        await using var produccion = api.WithWebHostBuilder(b => b.UseSetting("Lectura:PermitirRedesPrivadas", "false"));
        var admin = await CuentaEnAsync(produccion);

        foreach (var host in new[] { "localhost", "10.0.0.5", "169.254.169.254", "::1" })
        {
            var r = await admin.PostAsJsonAsync("/api/v1/conexiones/probar-lectura",
                new { host, baseDatos = "x", usuario = "x", clave = "x" });
            var cuerpo = await r.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("red_no_permitida", cuerpo.GetProperty("error").GetProperty("codigo").GetString());
        }
        // Tampoco se puede crear.
        var crear = await admin.PostAsJsonAsync("/api/v1/conexiones", new
        {
            nombre = "Interna", tipo = "lectura", lectura = new { host = "127.0.0.1", baseDatos = "x", usuario = "x", clave = "x" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, crear.StatusCode);
    }

    [Fact]
    public async Task PermisosYAccionesQueNoAplican()
    {
        var (admin, id, fuente) = await CrearAsync();

        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/v1/conexiones/{id}/rotar", null)).StatusCode);

        var analista = await api.UsuarioAsync(admin, "analista");
        Assert.Equal(HttpStatusCode.Forbidden, (await analista.PostAsJsonAsync("/api/v1/conexiones/probar-lectura", Acceso(fuente))).StatusCode);

        var otro = await api.CuentaNuevaAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await otro.PutAsJsonAsync($"/api/v1/conexiones/{id}/lectura", new { intervaloMinutos = 30 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.PostAsJsonAsync("/api/v1/conexiones/probar-lectura", new { conexionId = id })).StatusCode);

        var intervalo = await admin.PutAsJsonAsync($"/api/v1/conexiones/{id}/lectura", new { intervaloMinutos = 5 });
        Assert.Equal(HttpStatusCode.BadRequest, intervalo.StatusCode);

        // Revocada: no se lee más.
        (await admin.PostAsync($"/api/v1/conexiones/{id}/revocar", null)).EnsureSuccessStatusCode();
        await LeerAhoraAsync(id);
        Assert.Equal(0, (await EstadoAsync(admin, id)).GetProperty("entregas").GetProperty("total").GetInt64());
    }
}
