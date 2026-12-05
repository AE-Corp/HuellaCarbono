# Spec: recepcion-facturas

Módulo 4 de `MAPA-facturas-automaticas.md`. Estado: **aprobada el 03/12/2026 e implementada**.

## Objetivo
Que una herramienta conectada envíe una factura con **una sola petición HTTP** y la app la reciba de forma
segura y sin duplicados: comprueba la llave, guarda el archivo original, lo lee con `lector-dte`, deja cada
documento listo para procesar y responde de inmediato qué recibió. Reenviar lo mismo no duplica nada.

Este módulo **no** crea registros ni aplica reglas (`procesamiento-automatico`, que se engancha justo después y
completará la misma respuesta) ni tiene pantalla (`panel-entregas`).

**Usuarios:** la herramienta del cliente (ERP, CRM, base de datos, script, Zapier/Make/n8n/Power Automate), y
los módulos siguientes, que leen lo recibido.

### Historias
1. Como herramienta, envío el XML tal cual con
   `curl -H "Authorization: Bearer hc_…" -H "Content-Type: application/xml" --data-binary @factura.xml <url>/entrada/facturas`
   y recibo `201` con el N.º de entrega y los documentos que traía (clave, tipo, folio).
2. Como herramienta sin código (Make, Power Automate, Zapier), envío el archivo como **multipart** (campo de
   archivo) o, si lo saco de una base de datos, como **JSON** con el contenido en base64.
3. Como herramienta, si se cae la red y reintento, el mismo archivo no se registra dos veces: recibo la misma
   entrega con `repetida: true`. Si la factura cambió (otro contenido), es una entrega nueva.
4. Como herramienta, si envío un PDF, la app lo guarda y responde `sin_leer` (por ahora solo lee XML); si envío
   algo que no es una factura, recibo `422` con el motivo, y la entrega queda registrada para que el admin la vea.
5. Como herramienta, consulto `GET /entrada/facturas/{id}` para conocer el estado de una entrega.
6. Como desarrollador, con `herramientas/erp-demo/enviar.sh` las facturas pendientes de `erp_demo` se envían
   solas y quedan marcadas; si modifico una factura en DBeaver, solo esa se reenvía.

## Diseño

### `POST /entrada/facturas` (llave de conexión; fuera de `/api/v1`, sin cookie ni CSRF)
Formatos aceptados según `Content-Type`:

| Content-Type | Cuerpo | Nombre del archivo |
|---|---|---|
| `application/xml`, `text/xml`, `application/pdf`, `application/octet-stream` | el archivo tal cual | cabecera `X-Archivo` o `?archivo=` (opcional) |
| `multipart/form-data` | el primer campo de tipo archivo | el del archivo |
| `application/json` | `{ "archivo": "f.xml", "contenidoBase64": "…" }` | `archivo` |

- Tamaño máximo 2 MB (`413 archivo_grande`); otro `Content-Type` → `415 formato_no_soportado`; vacío → `400`.
- Se calcula el **SHA-256** de los bytes. Si la organización ya recibió ese archivo, no se crea nada: se devuelve
  la entrega existente con `repetida: true` y **el mismo código de estado** que la primera vez (un reintento ve
  siempre la misma respuesta).
- Si es nuevo: se guarda la entrega con el archivo original y se lee:
  - PDF (`%PDF`) → estado `sin_leer`, `201`.
  - XML con DTE → estado `recibida`, `201`; cada DTE leído queda en `entrega_documento` con estado `pendiente`.
    Los DTE con error de un envío múltiple no impiden los demás: van en `errores` con su índice.
  - Error del archivo completo (`no_es_xml`, `no_es_dte`, `xml_no_permitido`, `demasiados_documentos`) o ningún
    DTE válido → estado `rechazada`, `422`, con `errores`.

Respuesta (igual en `POST` y `GET`):
```json
{
  "entregaId": 123,
  "estado": "recibida",            // recibida | sin_leer | rechazada  (procesamiento-automatico agregará procesada, por_asignar, …)
  "repetida": false,
  "recibidaEn": "2026-12-03T14:05:00Z",
  "archivo": "factura-1001.xml",
  "documentos": [ { "indice": 0, "clave": "76111111-6/33/1001", "tipo": 33, "folio": 1001, "estado": "pendiente" } ],
  "errores": [ { "codigo": "campo_faltante", "mensaje": "Falta el campo «Folio».", "indice": 1, "campo": "Folio" } ]
}
```

### `GET /entrada/facturas/{id}` (llave de conexión)
Estado de una entrega de **la misma organización**; de otra → 404.

### Datos (migración `db/15_recepcion_facturas.sql`, idempotente)
```sql
CREATE TABLE IF NOT EXISTS entrega (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    conexion_id     BIGINT NOT NULL REFERENCES conexion(id),
    archivo         TEXT NOT NULL,
    tipo_contenido  TEXT NOT NULL,
    tamano          INT NOT NULL,
    hash_sha256     TEXT NOT NULL,
    contenido       BYTEA NOT NULL,              -- el archivo original (evidencia)
    estado          TEXT NOT NULL CHECK (estado IN ('recibida', 'sin_leer', 'rechazada')),
    errores         JSONB NOT NULL DEFAULT '[]',
    recibida_en     TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (organizacion_id, hash_sha256)
);
CREATE TABLE IF NOT EXISTS entrega_documento (
    id              BIGSERIAL PRIMARY KEY,
    entrega_id      BIGINT NOT NULL REFERENCES entrega(id),
    indice          INT NOT NULL,
    clave           TEXT NOT NULL,               -- RUT emisor/tipo/folio
    rut_emisor      TEXT NOT NULL,
    tipo_dte        SMALLINT NOT NULL,
    folio           BIGINT NOT NULL,
    fecha_emision   DATE NOT NULL,
    estado          TEXT NOT NULL DEFAULT 'pendiente',   -- los demás estados los define procesamiento-automatico
    UNIQUE (entrega_id, indice)
);
CREATE INDEX IF NOT EXISTS ix_entrega_documento_clave ON entrega_documento (clave);
CREATE INDEX IF NOT EXISTS ix_entrega_org_fecha ON entrega (organizacion_id, recibida_en DESC);
```
- La entrega guarda `conexion_id`: así se sabe qué herramienta envió cada archivo (y su usuario técnico).
- No se escribe en `log_auditoria`: la tabla `entrega` es el registro de lo recibido. Los registros de actividad
  que se creen después sí se auditan (`procesamiento-automatico`).
- Concurrencia: dos envíos simultáneos del mismo archivo → el índice único deja pasar uno; el otro responde como
  repetido.

### Herramienta de prueba `herramientas/erp-demo/enviar.sh`
Lee `factura_pendiente` de `erp_demo`, envía cada XML a `POST /entrada/facturas` con la llave
(`HUELLA_LLAVE`, `HUELLA_URL`) y guarda en la factura `enviada_en` y `respuesta_envio` (código + entrega). Es el
ejemplo de referencia de «la conexión más simple posible» para un sistema con base de datos.

## Tech Stack
Lo existente, sin dependencias nuevas: ASP.NET Core minimal API (lectura de cuerpo crudo y `IFormFile`), Npgsql,
PostgreSQL, `LectorDte`. El script de prueba usa `bash`, `curl` y `psql` (vía `docker exec`).

## Commands
```
Migración:      docker exec -i pg-huella psql -U postgres -d huella < db/15_recepcion_facturas.sql
Pruebas:        dotnet test --filter "FullyQualifiedName~Recepcion"
Todas:          dotnet test
Envío de prueba: HUELLA_LLAVE=hc_… herramientas/erp-demo/enviar.sh
Manual:         curl -H "Authorization: Bearer hc_…" -H "Content-Type: application/xml" \
                     --data-binary @herramientas/erp-demo/xml/76111111-6_33_1001.xml http://localhost:5080/entrada/facturas
```

## Project Structure
```
db/15_recepcion_facturas.sql
src/HuellaCarbono.Api/Endpoints/RecepcionEndpoints.cs   → POST y GET /entrada/facturas
src/HuellaCarbono.Api/Facturas/ServicioRecepcion.cs     → hash, guardado, lectura y armado de la respuesta
src/HuellaCarbono.Api/Endpoints/ConexionesEndpoints.cs  → registra las rutas nuevas en MapEntrada
tests/HuellaCarbono.Api.Integracion/RecepcionTests.cs
herramientas/erp-demo/enviar.sh, herramientas/erp-demo/README.md
README.md, docs/api.md
```

## Code Style
Igual que los módulos anteriores: endpoint delgado, la lógica en un servicio, SQL explícito, errores con código
estable y mensaje en español que dice qué hacer.
```csharp
// Un reintento del mismo archivo ve exactamente la misma respuesta que el primer envío.
var previa = await BuscarPorHashAsync(conn, tx, org, hash);
if (previa is not null)
    return Respuesta(previa with { Repetida = true });
```

## Testing Strategy
Integración (`RecepcionTests`, con `ApiConBaseDePrueba` y las muestras de `Muestras/dte`):
- XML crudo, multipart y JSON → `201`, `recibida`, documentos con clave/tipo/folio; `GET` devuelve lo mismo.
- Mismo archivo dos veces (incluso por formatos distintos) → misma entrega, `repetida: true`, mismo código.
- Archivo cambiado (otra cantidad) → entrega nueva.
- `envio-3-dte.xml` → 2 documentos + 1 error con índice, estado `recibida`.
- PDF → `sin_leer` y bytes guardados; XML no DTE, XXE, vacío → `422`/`400` y entrega `rechazada` registrada.
- 2 MB + 1 byte → `413`; `text/plain` → `415`.
- Sin llave / llave revocada → `401`; cookie de sesión → `401`; entrega de otra organización → `404`.
- Envíos simultáneos del mismo archivo → una sola entrega.
- El contenido guardado es idéntico byte a byte al enviado (ISO-8859-1 intacto).

Prueba manual del script: 61 facturas enviadas → 61 entregas `recibida`; segunda ejecución → nada que enviar;
modificar una factura en `erp_demo` → solo esa se reenvía y crea una entrega nueva.

## Boundaries
- **Siempre:** guardar el archivo original sin modificar; deduplicar por hash dentro de la organización;
  responder lo mismo ante reintentos; limitar tamaño antes de leer el cuerpo completo; filtrar por organización.
- **Preguntar antes:** procesar en segundo plano (cola); borrar o caducar entregas antiguas; aceptar otros formatos
  (CFDI, UBL, ZIP con varios XML); aceptar la llave en la URL.
- **Nunca:** crear registros de actividad en este módulo; aceptar cookies de sesión en `/entrada`; devolver
  contenido de otra organización; registrar el contenido del archivo en los logs.

## Success Criteria
1. `curl --data-binary @factura.xml` con la llave crea una entrega `recibida` con sus documentos en menos de 1 s.
2. Reenviar el mismo archivo 3 veces deja **una** entrega y las 3 respuestas son iguales (salvo `repetida`).
3. `enviar.sh` sobre `erp_demo`: 61 entregas; al reejecutarlo, 0 envíos; al modificar una factura, 1 envío nuevo.
4. Ningún envío de una organización es visible ni consultable desde otra.
5. `dotnet test` pasa completo.

## Decisiones (antes «Open Questions»)
1. **Retención:** las entregas y su archivo original se conservan indefinidamente como evidencia. La limpieza, si
   hace falta, se decide aparte.
2. **Entregas rechazadas:** se registran igual (con su contenido) para que el admin vea en `panel-entregas` qué
   envió mal su herramienta. Reenviar el mismo archivo rechazado devuelve la misma entrega y el mismo `422`.

## Precisiones de la verificación (03/12/2026)
- El límite de 2 MB es `LectorDte.TamanoMaximo` (2 000 000 bytes) y se aplica al **archivo**; el cuerpo de la
  petición puede ser algo mayor en multipart y en JSON (base64 ocupa 4/3). El cuerpo se lee con tope: nunca se
  carga en memoria más de lo permitido.
- Solo se registra una entrega cuando llega un archivo completo. Sin llave (`401`), formato no soportado (`415`),
  demasiado grande (`413`), cuerpo vacío o JSON/base64 mal formado (`400`) responden sin guardar nada.
- Sin nombre de archivo se guarda `sin-nombre`; del nombre recibido solo se usa la parte final (sin carpetas), hasta
  200 caracteres.
- La deduplicación usa `insert … on conflict do nothing` sobre `(organizacion_id, hash_sha256)`: el envío
  simultáneo que pierde lee la entrega ganadora y responde como repetido.
- Las notas de crédito/débito se reciben como cualquier DTE (`pendiente`); qué hacer con ellas lo decide
  `procesamiento-automatico`.
- `iniciar.sh` aplica `db/15_recepcion_facturas.sql` en cada arranque, como las migraciones 12–14.
