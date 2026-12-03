# Spec: conexiones

Módulo 1 de `MAPA-facturas-automaticas.md`. Estado: **implementado** (aprobada el 03/12/2026).

## Objetivo
Que un administrador conecte cualquier herramienta externa a su organización en menos de un minuto:
crea una conexión, copia una URL y una llave, y la herramienta queda autorizada para enviar datos a la app.
Este módulo **no** recibe facturas (eso es `recepcion-facturas`); entrega la identidad y el permiso que los
demás módulos usan, más un endpoint de prueba para confirmar que la conexión funciona.

**Usuarios:** el administrador de la organización (configura) y la herramienta externa (se autentica).

### Historias
1. Como admin, creo una conexión con un nombre («ERP SAP», «Carpeta Drive facturas») y veo **una sola vez**
   su llave secreta, con botón para copiarla, junto a la URL base.
2. Como admin, veo mis conexiones: nombre, inicio de la llave (`hc_7Kp2…`), fecha de creación, último uso
   y estado (activa/revocada).
3. Como admin, **roto** la llave de una conexión (la anterior deja de funcionar al instante) o la **revoco**
   (definitivo), por ejemplo si se filtró.
4. Como herramienta, llamo a `GET /entrada/ping` con `Authorization: Bearer <llave>` y recibo la organización
   y el nombre de la conexión: así el admin comprueba la conexión antes de enviar facturas.
5. Como auditor, veo en el Historial quién creó, rotó o revocó cada conexión (nunca la llave).

## Diseño

### Llave
- Formato: `hc_` + 32 bytes aleatorios (`RandomNumberGenerator`) en base64url → 46 caracteres.
- Se guarda solo `SHA-256(llave)` en hex (la llave tiene 256 bits de entropía: no necesita PBKDF2 y así se
  busca por índice) y los primeros 8 caracteres como `prefijo` para mostrarla.
- Se devuelve en texto plano **solo** en la respuesta de crear y de rotar. Nunca en listados, logs ni auditoría.
- Comparación: búsqueda por hash en índice único (no hay comparación de cadenas en memoria).

### Autor técnico
Cada conexión tiene un usuario técnico propio (rol nuevo `conexion`) para que `registro_actividad.creado_por`
y `log_auditoria.usuario_id` sigan siendo un usuario real y el Historial muestre «ERP SAP» como autor, sin
cambiar las consultas existentes. Ese usuario:
- tiene `email` interno `conexion-<guid>@conexiones.invalid`, `hash_clave` aleatorio inutilizable y no puede iniciar sesión;
- no aparece en «Usuarios» ni cuenta para la regla «siempre debe quedar un administrador activo»;
- se desactiva al revocar la conexión.

### Datos (migración `db/13_conexiones.sql`, idempotente)
```sql
ALTER TYPE rol_usuario ADD VALUE IF NOT EXISTS 'conexion';

CREATE TABLE IF NOT EXISTS conexion (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    usuario_id      BIGINT NOT NULL UNIQUE REFERENCES usuario(id),  -- autor técnico
    nombre          TEXT NOT NULL,
    prefijo_llave   TEXT NOT NULL,
    hash_llave      TEXT NOT NULL UNIQUE,
    activa          BOOLEAN NOT NULL DEFAULT TRUE,
    creada_por      BIGINT NOT NULL REFERENCES usuario(id),
    creado_en       TIMESTAMPTZ NOT NULL DEFAULT now(),
    ultimo_uso      TIMESTAMPTZ,
    revocada_en     TIMESTAMPTZ
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_conexion_nombre ON conexion (organizacion_id, lower(nombre)) WHERE activa;
```

### API de administración (política `Admin`, bajo `/api/v1`, con la cabecera CSRF de siempre)
| Método | Ruta | Respuesta |
|---|---|---|
| GET | `/conexiones` | `[{ id, nombre, prefijo, activa, creadoEn, ultimoUso, revocadaEn }]` |
| POST | `/conexiones` `{ nombre }` | 201 `{ id, nombre, prefijo, llave, urlBase }`. Nombre 2–60 caracteres; repetido entre activas → 409 `nombre_duplicado`; más de 10 activas → 409 `limite_conexiones` |
| PUT | `/conexiones/{id}` `{ nombre }` | 200. Revocada → 409 `conexion_revocada` |
| POST | `/conexiones/{id}/rotar` | 200 `{ llave, prefijo }`. La llave anterior deja de valer en la misma transacción |
| POST | `/conexiones/{id}/revocar` | 200. Irreversible; desactiva el usuario técnico. Ya revocada → 409 |

Conexión de otra organización → 404. Cada acción escribe en `log_auditoria` (entidad `conexion`, acciones
`crear`, `editar`, `rotar`, `revocar`) en la misma transacción, con nombre y prefijo, nunca la llave.
`urlBase` sale de la configuración `Entrada:UrlPublica` (por defecto la URL de la propia petición).

### Autenticación de herramientas (rutas `/entrada/*`)
- Esquema de autenticación nuevo `Conexion`: lee `Authorization: Bearer hc_…`, calcula el hash, busca una
  conexión **activa** y crea un principal con los mismos claims que una sesión (`NameIdentifier` = usuario
  técnico, `org`, rol `conexion`) más el claim `conexion` = id. Política `Conexion` que exige ese esquema.
- Separación estricta: `/entrada/*` solo acepta llaves (una cookie de sesión no sirve) y `/api/v1/*` no acepta
  llaves. `/entrada` queda fuera del filtro CSRF porque no usa cookies.
- Llave ausente, mal formada, desconocida o revocada → 401 con el mismo cuerpo
  `{ codigo: "llave_invalida", mensaje }` (no se revela cuál de los casos fue).
- Límite: 120 peticiones por minuto por conexión (429 con `Retry-After`); 30 intentos fallidos por minuto
  por IP para frenar adivinanzas.
- `ultimo_uso` se actualiza como máximo una vez por minuto por conexión, para no escribir en cada petición.
- `GET /entrada/ping` → 200 `{ organizacion, conexion }`.

### Pantalla (web, solo admin)
Página «Conexiones» en el menú lateral (`#/conexiones`, junto a Instalaciones y Factores): tabla de
conexiones; botón «Nueva conexión» (diálogo con nombre); al crear o rotar, un diálogo muestra la llave y la
URL con botones de copiar y el aviso «No se volverá a mostrar». Acciones por fila: renombrar, rotar, revocar
(con confirmación). Los ejemplos de uso por herramienta quedan para `panel-entregas`.

## Tech Stack
Lo existente, sin dependencias nuevas: .NET 10 (ASP.NET Core minimal APIs, Npgsql sin ORM), PostgreSQL 16,
React + TypeScript + Vite, xUnit.

## Commands
```
Base:            docker compose up -d
Migración:       docker exec -i pg-huella psql -U postgres -d huella < db/13_conexiones.sql
Pruebas:         dotnet test
Solo módulo:     dotnet test tests/HuellaCarbono.Api.Integracion --filter "FullyQualifiedName~Conexiones"
API:             dotnet run --project src/HuellaCarbono.Api
Web (tipos+build): cd web && npm run build
Web dev:         cd web && npm run dev
```

## Project Structure
```
db/13_conexiones.sql                                  → migración (idempotente)
src/HuellaCarbono.Api/Seguridad/LlaveConexion.cs      → generar llave, hash, prefijo
src/HuellaCarbono.Api/Seguridad/AutenticacionConexion.cs → esquema y handler `Conexion`
src/HuellaCarbono.Api/Endpoints/ConexionesEndpoints.cs → API de administración + /entrada/ping
src/HuellaCarbono.Api/Program.cs                      → registrar esquema, política, límite y rutas
src/HuellaCarbono.Api/Endpoints/UsuariosEndpoints.cs, AuthEndpoints.cs, Datos/RepoUsuarios.cs
                                                      → excluir rol `conexion` de Usuarios y del login
web/src/Conexiones.tsx, web/src/api.ts, web/src/tipos.ts, componentes/Marco.tsx, App.tsx
tests/HuellaCarbono.Api.Integracion/ConexionesTests.cs
tests/HuellaCarbono.Api.Tests/LlaveConexionTests.cs
README.md, docs/api.md                                → documentar
```

## Code Style
El de los endpoints actuales: minimal API por grupo, SQL explícito con `ds.Comando`, errores con
`Resp.Error(estado, codigo, mensaje)` y mensajes en español para la persona, auditoría en la misma transacción.
```csharp
private static async Task<IResult> Rotar(long id, ClaimsPrincipal user, NpgsqlDataSource ds, HttpRequest req)
{
    var u = user.Usuario();
    var llave = LlaveConexion.Generar();
    await using var conn = await ds.OpenConnectionAsync();
    await using var tx = await conn.BeginTransactionAsync();
    await using (var cmd = conn.Comando(tx,
        "update conexion set hash_llave = @h, prefijo_llave = @p where id = @id and organizacion_id = @o and activa",
        ("h", llave.Hash), ("p", llave.Prefijo), ("id", id), ("o", u.OrganizacionId)))
    {
        if (await cmd.ExecuteNonQueryAsync() == 0)
            return Resp.Error(404, "no_existe", "La conexión no existe o está revocada.");
    }
    await Db.AuditarAsync(conn, tx, u.Id, "conexion", id, "rotar", null,
        JsonSerializer.Serialize(new { prefijo = llave.Prefijo }));   // nunca la llave
    await tx.CommitAsync();
    return Results.Ok(new { llave = llave.Texto, prefijo = llave.Prefijo });
}
```
Nombres en español como el resto del código; comentarios que explican el porqué.

## Testing Strategy
- **Unitarias** (`HuellaCarbono.Api.Tests/LlaveConexionTests.cs`): formato y longitud de la llave, dos llaves
  nunca iguales, hash determinista, prefijo correcto, rechazo de formatos inválidos.
- **Integración** (`HuellaCarbono.Api.Integracion/ConexionesTests.cs`, con `ApiConBaseDePrueba`):
  - crear → la llave funciona en `/entrada/ping` y devuelve la organización correcta;
  - rotar → la llave vieja da 401 y la nueva 200; revocar → 401 y el usuario técnico queda inactivo;
  - la llave no aparece en `GET /conexiones` ni en `/auditoria`;
  - analista, revisor y auditor → 403 en la API de administración; otra organización → 404;
  - cookie de sesión en `/entrada/ping` → 401; llave en `/api/v1/registros` → 401;
  - nombre duplicado y límite de 10 → 409; usuario técnico no aparece en `/usuarios` ni puede iniciar sesión;
  - límite de peticiones → 429 (con el límite bajado por configuración, como `Auth:IntentosPorMinuto`).
- Las 185 pruebas actuales siguen pasando. `npm run build` sin errores de tipos.

## Boundaries
- **Siempre:** guardar solo el hash de la llave; auditar en la misma transacción; filtrar por organización en
  cada consulta; mismo 401 para cualquier llave inválida; migración idempotente; pruebas antes de commit.
- **Preguntar antes:** cambiar el formato o la longitud de la llave; aceptar la llave en la URL (`?llave=`)
  para herramientas que no permiten cabeceras; agregar dependencias; cambiar los límites por defecto.
- **Nunca:** registrar la llave en logs, auditoría o respuestas que no sean crear/rotar; aceptar llaves en
  `/api/v1` o cookies en `/entrada`; permitir que el usuario técnico inicie sesión o administre.

## Success Criteria
1. Un admin crea una conexión y, con `curl -H "Authorization: Bearer <llave>" <url>/entrada/ping`, recibe
   el nombre de su organización en menos de un minuto desde que abrió la página.
2. Tras rotar o revocar, la llave anterior responde 401 en la petición siguiente.
3. En la base solo existe el hash: `select count(*) from conexion where hash_llave like 'hc_%'` = 0.
4. Ningún rol distinto de admin puede crear, ver, rotar ni revocar conexiones (403).
5. Historial muestra crear/editar/rotar/revocar con autor y prefijo, sin la llave.
6. `dotnet test` y `npm run build` pasan.

## Open Questions
Resueltas al aprobar: sin llave en la URL por ahora; límites de 10 conexiones y 120 peticiones/minuto;
`Entrada:UrlPublica` configurable (por defecto la URL de la petición).

1. **Llave en la URL:** algunas herramientas simples solo permiten configurar una URL (sin cabeceras). ¿Aceptamos
   `?llave=` como alternativa, sabiendo que la llave puede quedar en logs de proxies? Propuesta: no en este
   módulo; decidir en `panel-entregas` si aparece una herramienta real que lo necesite.
2. **Límite de 10 conexiones activas por organización y 120 peticiones/minuto por conexión:** ¿te sirven?
3. **URL pública:** en producción, ¿la API tendrá un dominio propio (para `Entrada:UrlPublica`)? En desarrollo
   las herramientas en la nube (Zapier, Make) no pueden llegar a `localhost`; se prueba con curl o n8n local.
