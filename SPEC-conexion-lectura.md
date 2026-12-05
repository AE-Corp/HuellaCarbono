# Spec: conexion-lectura

Segundo tipo de conexión. Estado: **aprobada el 05/12/2026 e implementada** (intervalo 60/15 min y 500 facturas por lectura;
la persistencia de las llaves de Data Protection va como cambio aparte).
Depende de `conexiones`, `recepcion-facturas` y `estado-conexiones`.

## Objetivo
Además de «la fuente envía» (llave `hc_…`, lo que existe), que el administrador pueda conectar una base de datos
del cliente para que **Huella lea las facturas por sí misma**, sin agente ni script del lado del cliente: el
cliente autoriza una sola vez entregando un acceso de solo lectura.

| | `envio` (existe) | `lectura` (nuevo) |
|---|---|---|
| Quién inicia | La herramienta del cliente | Huella, cada N minutos o con «Sincronizar» |
| Se configura | Llave secreta | Servidor, puerto, base, usuario y contraseña de solo lectura, vista |
| Sincronización | La fuente informa su inventario | Huella arma el inventario al leer: siempre exacto |
| Botón «Sincronizar» | Solicitud que toma el agente | Solicitud que toma el lector de Huella en segundos |

**Contexto que acota el alcance:** Huella correrá en la nube y aún no hay clientes. Por eso: solo **PostgreSQL**
(ya está Npgsql, sin dependencias nuevas), solo bases **accesibles desde internet** (RDS, Azure, Supabase, Neon…) y
bloqueo de redes privadas en producción. SQL Server, MySQL o túneles se deciden cuando haya un cliente real.

### Historias
1. Como admin, al crear una conexión elijo «Huella lee la base de datos», ingreso los datos de acceso, aprieto
   **«Probar conexión»** y veo si conecta, si la vista tiene las columnas correctas y cuántas facturas hay.
2. Como admin, guardo la conexión y Huella empieza a leer sola cada 60 minutos (configurable, mínimo 15).
3. Como admin, en «Ver estado» veo «Última lectura hace 3 min · 5 facturas nuevas», o el error si falló
   («No se pudo conectar: tiempo agotado»), y la sincronización exacta con la fuente.
4. Como admin, aprieto «Sincronizar» y Huella lee en ese momento (sin agente).
5. Como admin, cambio la contraseña o el intervalo sin ver nunca la contraseña guardada.
6. Como desarrollador, conecto `erp_demo` en modo lectura sin `enviar.sh` ni `agente.sh`.

## Diseño

### Contrato con la base del cliente: una vista de columnas fijas
El cliente crea una vista (por defecto `huella_facturas`) y un usuario que solo puede leerla:
```sql
CREATE VIEW huella_facturas AS
  SELECT rut_emisor, tipo_dte, folio, xml, actualizada_en FROM factura;   -- xml: bytea con el DTE tal cual
CREATE ROLE huella_lector LOGIN PASSWORD '…';
GRANT SELECT ON huella_facturas TO huella_lector;
```
| Columna | Tipo | Uso |
|---|---|---|
| `rut_emisor`, `tipo_dte`, `folio` | text, int, bigint | Clave del documento (inventario, sin bajar el XML) |
| `xml` | bytea | El archivo que se recibe, igual que `POST /entrada/facturas` |
| `actualizada_en` | timestamptz | Lectura incremental |

Vista y no SQL libre: el cliente decide qué expone, Huella nunca ejecuta texto escrito por el admin y el nombre de
la vista se valida como identificador (`esquema.nombre`, letras, números y `_`) y se cita.

### Cada lectura
1. Conecta (tiempo límite 10 s), transacción **`READ ONLY`**, `statement_timeout` 60 s.
2. **Inventario:** `select rut_emisor, tipo_dte, folio, encode(sha256(xml), 'hex')` de toda la vista (hasta
   20 000 filas) → reemplaza `inventario_documento` de la conexión, igual que `POST /entrada/inventario`.
3. **Facturas a traer:** las del inventario que no están `al_dia` en Huella (faltan o cambiaron), hasta 500 por
   lectura y 2 MB cada una; se piden por clave y cada XML pasa por `ServicioRecepcion.RecibirAsync` (mismo hash,
   misma deduplicación, `entrega.conexion_id` = esta conexión). Si quedan más, la siguiente lectura continúa.
   (Comparar por hash hace innecesaria `actualizada_en` para la corrección; se usa solo para ordenar: primero lo
   más reciente.)
4. Guarda `ultima_lectura_en`, `ultimo_resultado` («5 nuevas, 1 actualizada») o `ultimo_error` y calcula
   `siguiente_lectura_en`.

### Lector en segundo plano
`BackgroundService` en la API: cada 30 s toma (`for update skip locked`, sirve con varias instancias) las
conexiones `lectura` activas con `siguiente_lectura_en <= now()` **o** con una solicitud de sincronización
`pendiente`. Para el botón reutiliza `solicitud_sincronizacion`: el lector la pasa a `en_curso` y la termina con el
mismo resumen, así el panel no cambia. Máximo 3 lecturas simultáneas.

### Seguridad
- **Contraseña cifrada** con ASP.NET Data Protection (incluido en .NET), propósito `conexion-lectura`. Nunca se
  devuelve en la API, ni en logs, ni en auditoría; al editar, vacío = se mantiene.
- **Prerrequisito para producción (cambio aparte):** persistir las llaves de Data Protection (hoy no se
  configuran; en desarrollo .NET las guarda en el perfil del usuario). En un contenedor se perderían al reiniciar:
  se cerrarían las sesiones y las contraseñas guardadas quedarían ilegibles (la lectura fallaría con
  `credenciales_ilegibles` y bastaría volver a ingresar la contraseña).
- **Red:** se resuelve el host y se rechazan direcciones privadas, loopback, link-local y de metadatos de la nube
  (`10/8`, `172.16/12`, `192.168/16`, `127/8`, `169.254/16`, `::1`, `fc00::/7`…) para que nadie use Huella para
  llegar a su red interna. `Lectura:PermitirRedesPrivadas=true` solo en Development y Testing (`erp_demo` está en
  localhost). La comprobación se hace al conectar, no solo al guardar (evita el cambio de DNS).
- **SSL** `Require` por defecto; `Prefer` solo con redes privadas permitidas.
- **Límites:** filas, tamaño, tiempos (arriba). Los mensajes de error que se guardan y muestran no incluyen la
  cadena de conexión.
- Auditoría: crear, editar (servidor, base, usuario, vista, intervalo; «contraseña cambiada: sí/no»), revocar.
  Las lecturas no se auditan (la tabla `entrega` es el registro), igual que la recepción.

### Datos (migración `db/20_conexion_lectura.sql`, idempotente)
```sql
ALTER TABLE conexion ADD COLUMN IF NOT EXISTS tipo TEXT NOT NULL DEFAULT 'envio' CHECK (tipo IN ('envio', 'lectura'));
ALTER TABLE conexion ALTER COLUMN hash_llave DROP NOT NULL;     -- lectura no tiene llave
ALTER TABLE conexion ALTER COLUMN prefijo_llave DROP NOT NULL;
CREATE TABLE IF NOT EXISTS conexion_lectura (
    conexion_id          BIGINT PRIMARY KEY REFERENCES conexion(id),
    host                 TEXT NOT NULL,
    puerto               INT NOT NULL DEFAULT 5432,
    base_datos           TEXT NOT NULL,
    usuario              TEXT NOT NULL,
    clave_cifrada        TEXT NOT NULL,
    vista                TEXT NOT NULL DEFAULT 'huella_facturas',
    intervalo_minutos    INT NOT NULL DEFAULT 60 CHECK (intervalo_minutos BETWEEN 15 AND 1440),
    ultima_lectura_en    TIMESTAMPTZ,                 -- última lectura correcta
    ultimo_intento_en    TIMESTAMPTZ,                 -- correcta o no
    ultimo_resultado     TEXT,
    ultimo_error         TEXT,
    siguiente_lectura_en TIMESTAMPTZ NOT NULL DEFAULT now()
);
```
Una conexión `lectura` también tiene usuario técnico (autor en el historial) y cuenta para el límite de 10.

### API (política `Admin`)
| Método | Ruta | |
|---|---|---|
| POST | `/conexiones/probar-lectura` | `{ host, puerto, baseDatos, usuario, clave, vista }` (o `{ conexionId }` para probar la guardada). No guarda nada. `{ ok, documentos, error: { codigo, mensaje } }`. Códigos: `red_no_permitida`, `no_conecta`, `credenciales`, `sin_vista`, `columnas_faltantes`, `tiempo_agotado` |
| POST | `/conexiones` | Agrega `tipo` (`envio` por defecto) y, si es `lectura`, `lectura: { host, puerto, baseDatos, usuario, clave, vista, intervaloMinutos }`. Prueba antes de guardar; si falla → 400 con el mismo código. 201 sin llave |
| PUT | `/conexiones/{id}/lectura` | Edita los datos de acceso (clave vacía = se mantiene) |
| GET | `/conexiones`, `/conexiones/{id}/estado` | Agregan `tipo` y, para `lectura`, `lectura: { host, puerto, baseDatos, usuario, vista, intervaloMinutos, ultimaLecturaEn, ultimoResultado, ultimoError, siguienteLecturaEn }` (sin clave) |

`rotar` no aplica a `lectura` (409). `estadoConexion` de `lectura`: `conectada` si la última lectura fue correcta,
`error` si falló, `nunca` si aún no lee, `revocada`.

### Pantalla
«Nueva conexión» pregunta primero el tipo (dos tarjetas: «La herramienta envía» / «Huella lee la base de datos»).
Formulario de lectura con «Probar conexión» y el SQL de ejemplo para crear la vista y el usuario, listo para copiar.
En la tabla, columna «Tipo». En «Ver estado», para `lectura`: última y próxima lectura, resultado o error y
«Editar acceso».

### erp_demo
`generar.py` crea la vista `huella_facturas` y el rol `huella_lector` (contraseña de desarrollo `lector-dev`).

## Tech Stack
Lo existente, sin dependencias nuevas: Npgsql (también para leer la fuente), ASP.NET Data Protection,
`BackgroundService`, React.

## Testing Strategy
- **Unitarias:** validación del nombre de la vista; clasificación de direcciones IP (privadas, loopback, metadatos,
  IPv6, IPv4 mapeada en IPv6); cifrado y descifrado de la contraseña; el error guardado no contiene la clave.
- **Integración** (la fuente es una base temporal en el mismo PostgreSQL de pruebas):
  - probar: correcta, contraseña mala, sin vista, falta una columna, red privada con `PermitirRedesPrivadas=false`;
  - crear `lectura` → la contraseña no aparece en ninguna respuesta, ni en auditoría, ni en texto plano en la base;
  - lectura: trae todo → Sincronizada; cambia un XML en la fuente → la siguiente lectura lo trae como entrega nueva;
    agrega una factura → la trae; más de 500 pendientes → continúa en la siguiente;
  - «Sincronizar» en `lectura` → la solicitud termina `completada` sin agente;
  - la transacción es de solo lectura (una vista que intenta escribir falla);
  - analista → 403; otra organización → 404; `rotar` en `lectura` → 409.
- Las 436 pruebas actuales siguen pasando; `npm run build` sin errores.

## Boundaries
- **Siempre:** solo lectura, tiempos y límites; contraseña cifrada y nunca devuelta; bloquear redes privadas en
  producción; reutilizar `ServicioRecepcion` (una sola forma de recibir).
- **Preguntar antes:** otros motores (SQL Server, MySQL → driver nuevo); SQL libre en vez de vista; túneles o
  agentes de red; bajar el intervalo mínimo de 15 min.
- **Nunca:** escribir en la base del cliente; mostrar o registrar la contraseña; ejecutar SQL escrito por el admin.

## Success Criteria
1. `erp_demo` conectada en modo lectura: sin scripts, en «Ver estado» aparece Sincronizada 66/66 tras la primera
   lectura.
2. Modificar una factura en DBeaver y apretar «Sincronizar» → en segundos llega la versión nueva.
3. En la base, `conexion_lectura.clave_cifrada` no contiene la contraseña en claro.
4. Con `PermitirRedesPrivadas=false`, `localhost` y `10.0.0.5` se rechazan con `red_no_permitida`.
5. `dotnet test` y `npm run build` pasan.

## Open Questions
Resueltas al aprobar: 60 min por defecto y 15 mínimo; 500 facturas por lectura; llaves de Data Protection en un
cambio aparte (prerrequisito para producción).
