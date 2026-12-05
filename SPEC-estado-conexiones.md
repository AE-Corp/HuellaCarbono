# Spec: estado-conexiones

Complemento de `conexiones` y `recepcion-facturas` (parte de lo que `MAPA-facturas-automaticas.md` llama
`panel-entregas`). Estado: **implementado** (pedido el 05/12/2026; decisión: la fuente informa su inventario).

## Objetivo
Que el administrador vea de un vistazo, en «Conexiones», si cada herramienta externa **está conectada** y si lo
que tiene la fuente **está sincronizado** con lo que recibió Huella, y qué facturas faltan o cambiaron.

Huella no se conecta a la base del cliente (las herramientas envían; Huella no sale a buscar ni guarda
credenciales ajenas). Para comparar, la fuente informa su **inventario**: la lista de documentos que tiene, con la
clave y el SHA-256 del archivo que envía (o enviaría).

### Historias
1. Como admin, en la tabla de conexiones veo dos etiquetas por conexión: **Conexión** (Conectada / Sin contacto
   reciente / Nunca usada / Revocada) y **Sincronización** (Sincronizada / N diferencias / Sin inventario).
2. Como admin, con «Ver estado» abro un panel con: último contacto, cifras de sincronización (en la fuente,
   al día, faltan, cambiaron, rechazadas, solo en Huella), la lista de diferencias y las últimas entregas.
   El panel se actualiza solo cada 30 s.
3. Como herramienta, envío `POST /entrada/inventario` con mi lista de documentos y recibo la misma comparación,
   con las claves que debo enviar o reenviar.
4. Como desarrollador, `herramientas/erp-demo/enviar.sh` informa el inventario de `erp_demo` al terminar.
5. Como admin, aprieto **«Sincronizar»** (por conexión, en el panel o «Sincronizar todas») y veo el avance:
   Solicitada → Sincronizando → Completada (con el resumen que informa la herramienta) o Fallida.

### Botón «Sincronizar» (agregado el 05/12/2026; decisión: la herramienta consulta)
Huella sigue sin conectarse a la fuente. El botón deja una **solicitud** y la herramienta, que consulta cada pocos
segundos, la toma, envía lo pendiente, informa el inventario y avisa el resultado. No requiere puertos abiertos en
el cliente (sirve detrás de un firewall y con scripts).

| Quién | Ruta | Efecto |
|---|---|---|
| Admin | `POST /api/v1/conexiones/{id}/sincronizar` | 201 solicitud `pendiente`; si ya hay una abierta, 200 con esa. Revocada → 409. Audita `conexion`/`sincronizar` |
| Herramienta | `POST /entrada/solicitud/tomar` | 200 y la pasa a `en_curso`, o 204 si no hay nada |
| Herramienta | `POST /entrada/solicitud/{id}/terminar` `{ estado: completada \| fallida, mensaje? }` | Solo una `en_curso` de la misma conexión (otra → 404; no en curso → 409). Mensaje hasta 500 caracteres |

Una solicitud `en_curso` sin resultado en 10 min pasa a `vencida` y no bloquea la siguiente. Una sola abierta por
conexión (índice único parcial). `GET /conexiones/{id}/estado` incluye `ultimaSolicitud`
(`{ id, estado, solicitadaEn, solicitadaPor, tomadaEn, terminadaEn, mensaje }`). El panel consulta cada 2 s mientras
hay una abierta y avisa si en 1 min nadie la tomó. Datos: `db/19_solicitud_sincronizacion.sql`.
Agente de referencia: `herramientas/erp-demo/agente.sh`.

## Diseño

### `POST /entrada/inventario` (llave de conexión)
```json
{ "documentos": [ { "clave": "76111111-6/33/1001", "hash": "<sha256 hex del archivo>" } ] }
```
- `clave` = `RUT emisor/tipo/folio`, igual que la que Huella lee del DTE (el RUT se normaliza: sin puntos, DV en
  mayúscula). `hash` es opcional: sin él solo se compara por clave (no se detectan cambios).
- Hasta 20 000 documentos y 4 MB. Lista vacía válida (fuente sin documentos). Clave inválida, hash que no es
  hex de 64, clave repetida o falta `documentos` → `400 inventario_invalido` con el índice del primero malo.
- Reemplaza el inventario anterior de esa conexión. Responde `200` con la comparación (ver abajo), con hasta
  1 000 diferencias.

### Comparación (por documento del inventario)
| Estado | Condición |
|---|---|
| `al_dia` | Hay una entrega de la organización con ese hash (recibida o sin leer), o sin hash y la clave ya llegó |
| `desactualizada` | La clave llegó, pero con otro archivo: la fuente lo cambió y no lo reenvió |
| `rechazada` | El archivo con ese hash llegó y fue rechazado (422): hay que corregirlo en la fuente |
| `falta` | La clave nunca llegó |

Además, `solo_en_huella`: claves recibidas por **esta** conexión que la fuente ya no informa (informativo).
Estado global: `sincronizada` si no hay `falta`, `desactualizada` ni `rechazada`; si no, `con_diferencias`.
El inventario se considera **vigente** si tiene menos de 24 h.

### Estado de la conexión
`revocada` (inactiva) · `nunca` (sin `ultimo_uso`) · `conectada` (último contacto hace menos de 24 h) ·
`sin_contacto` (más de 24 h). `ultimo_uso` ya lo actualiza la autenticación por llave.

### API de administración (política `Admin`)
- `GET /conexiones` agrega a cada conexión `estadoConexion` y `sincronizacion`
  (`{ estado, informadoEn, vigente, diferencias }` o `null` sin inventario).
- `GET /conexiones/{id}/estado` →
  `{ id, nombre, activa, prefijo, ultimoUso, estadoConexion, entregas: { total, recibidas, sinLeer, rechazadas, documentos }, ultimasEntregas: [{ id, archivo, estado, recibidaEn, documentos }], sincronizacion }`
  con `sincronizacion = { informadoEn, vigente, estado, enFuente, alDia, faltan, desactualizadas, rechazadas, soloEnHuella, diferencias: [{ clave, estado, entregaId }], diferenciasTruncadas } | null`
  (hasta 500 diferencias). Otra organización → 404.

### Datos (migración `db/18_inventario_fuente.sql`, idempotente)
`inventario_fuente (conexion_id PK, informado_en, total)` e `inventario_documento (conexion_id, clave, hash_sha256)`
con PK `(conexion_id, clave)`; índice `entrega (conexion_id, id desc)`. No se audita: no cambia datos del inventario
de emisiones.

## Boundaries
- **Siempre:** filtrar por organización; la comparación usa solo entregas de la organización de la conexión.
- **Nunca:** guardar credenciales de bases del cliente; mostrar la llave.

## Success Criteria
1. Tras `enviar.sh` sobre `erp_demo`, «Conexiones» muestra la conexión Conectada y Sincronizada 61/61.
2. Al modificar una factura en `erp_demo` e informar el inventario sin reenviarla → 1 `desactualizada`; al
   reenviarla → Sincronizada.
3. `dotnet test` y `npm run build` pasan.
