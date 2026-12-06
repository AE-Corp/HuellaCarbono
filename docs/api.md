# API REST — Plataforma de huella de carbono

Prefijo `/api/v1`. Autenticación JWT; rol verificado por endpoint.

## Autenticación y organización
| Método | Ruta | Descripción |
|---|---|---|
| POST | `/auth/login` | Emite token |
| GET/PUT | `/organizacion` | Datos y enfoque de límite organizacional |
| GET | `/organizacion/metas` | Todos los roles. `{ anioBase, metas: [{ id, alcance, anioObjetivo, porcentaje }] }`; `alcance` null = total de emisiones. Implementado |
| PUT | `/organizacion/anio-base` | Admin. `{ anioBase }` (null lo quita). Debe existir el período: 400 `periodo_inexistente`. Con metas, no se quita ni se mueve a un año igual o posterior a la primera meta: 409 `metas_incompatibles`. Historial: `organizacion`/`editar` con `anio_base`. Implementado |
| POST | `/organizacion/metas` | Admin. `{ alcance: null\|"1"\|"2"\|"3", anioObjetivo, porcentaje }`: año objetivo posterior al base y ≤ 2100; 0 < porcentaje ≤ 100, hasta 2 decimales. 201; 409 `sin_anio_base`, `meta_duplicada` (mismo alcance y año) o `limite_metas` (20). Historial: `meta_reduccion`/`crear`. Implementado |
| DELETE | `/organizacion/metas/{id}` | Admin. 204; otra organización 404. Historial: `meta_reduccion`/`eliminar`. Implementado |
| CRUD | `/instalaciones` | Instalaciones y centros de costo |
| DELETE | `/instalaciones/{id}` | Solo admin. Solo si no tiene registros de actividad (si los tiene: 409 `tiene_registros`) |
| CRUD | `/proveedores` | Proveedores |
| CRUD | `/usuarios` | Solo admin |

## Períodos
| Método | Ruta | Descripción |
|---|---|---|
| GET/POST | `/periodos` | Lista / crea período anual (`{ anio }`, solo admin, 1990 a año actual + 1; 409 si ya existe). Implementado. |
| POST | `/periodos/{id}/bloquear` | Cierra el período (solo admin, tras aprobación) |

## Factores de emisión
| Método | Ruta | Descripción |
|---|---|---|
| GET | `/factores?categoria=&region=&anio=` | Consulta de factores |
| PUT / DELETE | `/factores/{id}` | Solo admin y solo factores propios (catálogo común: 403). Usado en un período cerrado: 409 `usado_en_periodo_cerrado`. Responde `{ calculosAnulados }`: los cálculos de períodos abiertos que lo usaban quedan sin calcular |
| GET | `/fuentes-factor` | Fuentes y versiones |
| POST | `/fuentes-factor/importar` | Carga CSV de una fuente nueva (nueva versión) |

## Ingesta
| Método | Ruta | Descripción |
|---|---|---|
| GET | `/importaciones/plantillas/{categoria}` | Descarga plantilla CSV |
| POST | `/importaciones` | Sube archivo; responde `202` con `lote_id` |
| GET | `/importaciones/{lote_id}` | Estado y errores por fila |
| GET | `/importaciones/{lote_id}/errores` | CSV con filas rechazadas |

## Registros de actividad
| Método | Ruta | Descripción |
|---|---|---|
| GET | `/registros?periodo=&instalacion=&alcance=&estado=` | Listado paginado. Cada registro incluye `evidencias` (cantidad de archivos de respaldo) |
| POST | `/registros` | Ingreso manual |
| PUT | `/registros/{id}` | Solo en `borrador` o `revisado`, período no bloqueado. Un registro `revisado` vuelve a `borrador` |
| POST | `/registros/{id}/transicion` | Solo revisor. Body `{ "estado", "motivo" }`: borrador→revisado, revisado→aprobado, revisado/aprobado→borrador (motivo obligatorio). 403 otro rol, 409 `transicion_invalida` o `periodo_bloqueado`, 400 `motivo_requerido`. Historial: `revisar`, `aprobar`, `devolver` |
| POST | `/registros/transicion` | Selección múltiple, solo revisor. Body `{ "ids": [..], "estado", "motivo" }` (1–500 ids; repetidos cuentan una vez). Cada registro se procesa por separado con las mismas reglas y su propia entrada en el historial: 200 `{ estado, cambiados: [ids], rechazados: [{ id, codigo, mensaje }] }` con `codigo` `transicion_invalida`, `periodo_bloqueado` o `no_existe` (también para ids de otra organización). 400 selección vacía, más de 500 o `motivo_requerido`; 403 otro rol |
| GET | `/registros/{id}/evidencias` | Todos los roles. `[{ id, nombre, tipoContenido, tamano, hashSha256, subidoEn, subidoPor }]`. Otra organización: 404 `registro_no_encontrado`. Implementado |
| POST | `/registros/{id}/evidencias` | Admin y analista. `{ nombre, contenidoBase64 }`. PDF, PNG, JPG, WEBP o XML detectado por el contenido (SVG y HTML no): 400 `tipo_no_permitido`; vacío o base64 inválido 400 `archivo_invalido`; más de 10 MB 400 `archivo_muy_grande`. El nombre se limpia y lleva la extensión del tipo real. 201 con la evidencia. Período cerrado 409 `periodo_bloqueado`; mismo archivo (SHA-256) en el registro 409 `evidencia_duplicada`; más de 20 409 `limite_evidencias`. Se permite en cualquier estado del registro. Historial: `evidencia`/`crear`. Implementado |
| GET | `/evidencias/{id}/descargar` | Todos los roles. El archivo original, siempre como descarga (`Content-Disposition: attachment`, `nosniff`, `no-store`). Otra organización 404. Implementado |
| DELETE | `/evidencias/{id}` | Admin y analista. 204. Período cerrado 409 `periodo_bloqueado`; registro aprobado 409 `registro_no_editable` (conserva su respaldo). Historial: `evidencia`/`eliminar` con nombre y hash (no el archivo). Un registro con evidencias no se elimina (409 `tiene_evidencia`). Implementado |
| GET | `/registros/{id}/trazabilidad` | Todos los roles. `{ registro, calculo, factor, fuente }` del cálculo vigente: cantidad normalizada, kg CO2e, fecha y método; factor (descripción, región, unidad, valor, vigencia, `propio`); fuente (nombre, año, versión, `url`, `sinVerificar` = catálogo común sin enlace oficial). Sin cálculo vigente: `calculo`, `factor` y `fuente` en `null`. Otra organización o inexistente: 404 `registro_no_encontrado`. Las evidencias del registro van aparte (`/registros/{id}/evidencias`) |

## Cálculo
| Método | Ruta | Descripción |
|---|---|---|
| POST | `/periodos/{id}/calcular` | Job asíncrono; recalcula, marca cálculos previos como no vigentes |
| POST | `/periodos/{id}/importar` | Admin y analista. Cuerpo `{ archivo, formato, contenido | contenidoBase64, confirmar }`: `formato: "csv"` (por defecto) con el texto en `contenido`, o `formato: "xlsx"` con el archivo en base64 en `contenidoBase64` (se lee la hoja «Registros» o la primera visible; .xls no: 400 `archivo_invalido`). Máx. 2 MB y 2.000 filas. `confirmar: false` solo valida y responde `{ filas, validas, totalErrores, errores: [{ fila, columna, mensaje }], resumen }`. `confirmar: true` importa todo o nada: 201 `{ loteId, creados }`; con errores 422 (mismo informe); período cerrado 409; mismo archivo ya importado 409 `archivo_ya_importado`. Columnas: `instalacion;categoria;fecha_inicio;fecha_fin;cantidad;unidad;documento` |
| GET | `/periodos/{id}/importar/plantilla` | Admin y analista. Plantilla .xlsx del período con listas desplegables de instalaciones, categorías y unidades |
| GET | `/jobs/{id}` | Estado del job |
| GET | `/registros/sin-factor?periodo=` | Registros sin factor asignable (alertas) |

## Dashboards
| Método | Ruta | Descripción |
|---|---|---|
| GET | `/dashboard/resumen?periodo=` | Totales por alcance: `{ periodoId, totalTCo2e, porAlcance: [{ alcance, tCo2e }] }`. Período inexistente o de otra organización: vacío. Implementado |
| GET | `/dashboard/por-instalacion?periodo=` | `{ periodoId, totalTCo2e, instalaciones: [{ instalacionId, nombre, registros, tCo2e, porAlcance }] }`, de mayor a menor; solo instalaciones con cálculos. Implementado |
| GET | `/dashboard/por-categoria?periodo=` | `{ periodoId, totalTCo2e, categorias: [{ categoriaId, codigo, nombre, alcance, registros, tCo2e }] }`, de mayor a menor. Implementado |
| GET | `/dashboard/serie-mensual?periodo=` | `{ periodoId, anio, totalTCo2e, meses: [{ mes: "aaaa-mm", tCo2e, porAlcance }] }`. Siempre los 12 meses del año (más los meses fuera del año que cubra algún registro). Cada registro se reparte entre los meses que abarca según los días. Implementado |
| GET | `/dashboard/intensidad?periodo=&denominador=` | tCO₂e por ingreso o unidad producida |
| GET | `/dashboard/vs-anio-base?periodo=` | `{ periodoId, anio, anioBase, periodoBaseId, base, actual, variacion: { total, porAlcance }, metas: [{ id, alcance, anioObjetivo, porcentaje, baseTCo2e, objetivoTCo2e, esperadoTCo2e, actualTCo2e, reduccion, enCamino }] }`. `base`/`actual` = `{ totalTCo2e, porAlcance }`; variaciones y `reduccion` como fracción (−0,15 = 15 % menos), null si el año base no tiene emisiones. Trayectoria lineal: esperado = base × (1 − porcentaje × (año − año base) / (año objetivo − año base)), desde el año objetivo la meta completa; `enCamino` = actual ≤ esperado (null si no se puede evaluar). Sin año base: `anioBase`, `base` y `variacion` null. Implementado |
| GET | `/dashboard/calidad-datos?periodo=` | % de datos por nivel de calidad |

Paneles implementados: todos los roles; solo cuentan los cálculos vigentes. Cada cifra en t se redondea a 3 decimales
una sola vez, desde los kg sin redondear, por lo que el total coincide con Excel, PDF e Historial (las partes pueden
no sumar exactamente el total). `por-instalacion`, `por-categoria` y `serie-mensual` responden 404 `no_existe` para
un período inexistente o de otra organización.

## Reportes
| Método | Ruta | Descripción |
|---|---|---|
| GET | `/periodos/{id}/exportar?formato=xlsx\|pdf` | Descarga inmediata del inventario del período (resumen por alcance + registros con factor y fuente [n] + fuentes citadas con su enlace; en Excel, hoja «Fuentes»; en PDF, anexo «Fuentes de los factores»). Período cerrado: «cerrado el dd/mm/aaaa» (último `bloquear` del historial). Implementado. |
| POST | `/reportes` | Genera PDF/Excel (`{ periodo, formato, plantilla }`); asíncrono |
| GET | `/reportes/{id}/descargar` | Descarga el archivo |

## Auditoría
| Método | Ruta | Descripción |
|---|---|---|
| GET | `/auditoria?entidad=&id=&desde=&hasta=&pagina=&tamano=` | Consulta del log (admin y auditor). Paginada: `tamano` 1–100 (50 por defecto); responde `{ elementos, pagina, tamano, total, hayMas }` |

## Conexiones con herramientas externas
Administración (solo admin, sesión + cabecera CSRF):

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/conexiones` | `[{ id, nombre, prefijo, activa, creadoEn, ultimoUso, revocadaEn }]`. Nunca incluye la llave |
| POST | `/conexiones` | `{ nombre }` (2–60). 201 `{ id, nombre, tipo: "envio", prefijo, llave, urlBase }`: única vez que se ve la llave. 409 `nombre_duplicado` o `limite_conexiones` (10 activas). Con `tipo: "lectura"` y `lectura: { host, puerto, baseDatos, usuario, clave, vista, intervaloMinutos }` crea una conexión en la que Huella lee la base (ver abajo): prueba antes de guardar y responde 201 `{ id, nombre, tipo }` sin llave |
| PUT | `/conexiones/{id}` | `{ nombre }`. 409 `conexion_revocada` |
| POST | `/conexiones/{id}/rotar` | 200 `{ id, prefijo, llave, urlBase }`. La llave anterior deja de valer. En una de lectura → 409 `no_aplica` |
| POST | `/conexiones/reprocesar-facturas` | Vuelve a la cola lo «por asignar» y «rechazado» de la organización. `{ reintentados }` |
| POST | `/conexiones/probar-lectura` | `{ host, puerto?, baseDatos, usuario, clave, vista?, conexionId? }` (con `conexionId`, lo que falte se toma de la guardada). No guarda. 200 `{ ok, documentos, error: { codigo, mensaje } \| null }` |
| PUT | `/conexiones/{id}/lectura` | Edita el acceso (clave vacía = se mantiene). Prueba antes de guardar; 400 con el código del error |
| POST | `/conexiones/{id}/revocar` | Definitivo. 409 si ya estaba revocada |
| POST | `/conexiones/{id}/sincronizar` | Botón «Sincronizar»: 201 solicitud `{ id, estado: pendiente, solicitadaEn, solicitadaPor, tomadaEn, terminadaEn, mensaje }`; si ya hay una abierta (`pendiente`/`en_curso`), 200 con esa. 409 `conexion_revocada` |
| GET | `/conexiones/{id}/estado` | Panel de estado: `{ id, nombre, prefijo, activa, ultimoUso, urlBase, estadoConexion, entregas: { total, recibidas, sinLeer, rechazadas, documentos }, ultimasEntregas: [{ id, archivo, estado, recibidaEn, documentos }], sincronizacion, ultimaSolicitud, facturas: { totales: { pendientes, procesadas, porAsignar, rechazadas, registros }, problemas: [{ clave, estado, motivos: [{ codigo, mensaje, linea, item }], procesadoEn, entregaId }] } }` |

`estadoConexion`: `conectada` (contacto en las últimas 24 h), `sin_contacto`, `nunca` o `revocada`.
En una conexión de lectura: `conectada` (última lectura correcta), `error`, `nunca` o `revocada`; además `tipo`
(`envio` | `lectura`), `prefijo` (null en lectura) y `lectura: { host, puerto, baseDatos, usuario, vista,
intervaloMinutos, ultimaLecturaEn, ultimoIntentoEn, ultimoResultado, ultimoError, siguienteLecturaEn }` (nunca la clave).

**Conexiones de lectura**: Huella lee una vista
`(rut_emisor, tipo_dte, folio, xml bytea, actualizada_en)` de una base PostgreSQL del cliente, cada
`intervaloMinutos` (15–1440, 60 por defecto) o al apretar «Sincronizar». Transacción de solo lectura, 60 s por
consulta, hasta 20 000 filas y 500 facturas por lectura. Códigos de error: `red_no_permitida`, `no_conecta`,
`tiempo_agotado`, `credenciales`, `sin_vista`, `columnas_faltantes`, `columnas_invalidas`, `sin_permiso`,
`solo_lectura`, `demasiadas_filas`, `credenciales_ilegibles`. En producción solo direcciones públicas
(`Lectura:PermitirRedesPrivadas`, true por defecto solo en Development y Testing). `GET /conexiones`
incluye además `estadoConexion` y `sincronizacion: { estado, informadoEn, vigente, diferencias } | null`.

Rutas para las herramientas, **fuera de `/api/v1`** y solo con `Authorization: Bearer <llave>` (sin cookie ni
cabecera CSRF). Cualquier llave inválida → 401 `llave_invalida`; más de `Entrada:PeticionesPorMinuto` (120) por
conexión → 429 con `Retry-After`; más de `Entrada:LlavesInvalidasPorMinuto` (30) llaves inválidas por IP → 429.

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/entrada/ping` | `{ organizacion, conexion }`: prueba de la conexión |
| POST | `/entrada/facturas` | Recibe una factura. Ver abajo |
| GET | `/entrada/facturas/{id}` | Estado de una entrega de la misma organización (otra → 404 `no_existe`) |
| POST | `/entrada/inventario` | La fuente informa qué documentos tiene; responde la comparación con lo recibido. Ver abajo |
| POST | `/entrada/solicitud/tomar` | Toma la solicitud de sincronización pendiente de la conexión (200, pasa a `en_curso`) o 204 si no hay |
| POST | `/entrada/solicitud/{id}/terminar` | `{ estado: completada \| fallida, mensaje? }` (≤ 500). 404 si no es de la conexión; 409 `solicitud_no_en_curso`. Sin resultado en 10 min → `vencida` |

`POST /entrada/inventario` `{ documentos: [{ clave: "76111111-6/33/1001", hash?: "<sha256 hex del archivo>" }] }`
(hasta 20 000; reemplaza el inventario anterior de la conexión). `400 inventario_invalido` si falta `documentos`,
una clave no es `RUT/tipo/folio` válido, un hash no es hex de 64 o hay claves repetidas; `413` sobre 4 MB.
Respuesta (también `sincronizacion` del panel de estado):
`{ informadoEn, vigente, estado: sincronizada | con_diferencias, enFuente, alDia, faltan, desactualizadas, rechazadas, soloEnHuella, diferencias: [{ clave, estado: falta | desactualizada | rechazada | solo_en_huella, entregaId }], diferenciasTruncadas }`.
`vigente`: informado hace menos de 24 h. `sincronizada`: sin `falta`, `desactualizada` ni `rechazada`.

`POST /entrada/facturas` según `Content-Type`: `application/xml`, `text/xml`, `application/pdf` u
`application/octet-stream` con el archivo tal cual (nombre en la cabecera `X-Archivo` o `?archivo=`);
`multipart/form-data` (primer campo de archivo); `application/json` `{ archivo, contenidoBase64 }`.
Respuesta (igual en el GET):
`{ entregaId, estado: recibida | sin_leer | rechazada, repetida, recibidaEn, archivo, documentos: [{ indice, clave, tipo, folio, estado }], errores: [{ codigo, mensaje, indice, campo }] }`.
- `201`: XML con al menos un DTE válido (`recibida`; los DTE con error van en `errores` con su `indice`) o PDF (`sin_leer`).
- `422`: `rechazada` (`no_es_xml`, `no_es_dte`, `xml_no_permitido`, `demasiados_documentos`, o ningún DTE válido). Se registra igual.
- El mismo archivo (SHA-256) dentro de la organización devuelve la misma entrega con `repetida: true` y el mismo código.
- Sin registrar nada: `400` `archivo_vacio` / `formato_invalido` / `falta_archivo`, `413` `archivo_grande` (más de 2 000 000 bytes), `415` `formato_no_soportado`.

## Reglas de facturas
Solo admin (sesión + cabecera CSRF).

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/reglas` | `{ proveedores: [{ id, rutEmisor, nombre, itemContiene, categoriaId, categoria, unidad, instalacionId, instalacion }], instalaciones: [{ id, campo, valor, rutEmisor, instalacionId, instalacion, proveedor }] }` |
| POST / PUT / DELETE | `/reglas/proveedores[/{id}]` | `{ rutEmisor, nombre?, itemContiene?, categoriaId, unidad?, instalacionId? }`. 400 RUT inválido, categoría o unidad inexistente, instalación ajena; 409 `regla_duplicada` (mismo RUT e ítem) |
| POST / PUT / DELETE | `/reglas/instalaciones[/{id}]` | `{ campo: codigo_cliente \| direccion \| item, valor, rutEmisor?, instalacionId }`. Textos de al menos 3 caracteres; 409 `regla_duplicada` |
| POST | `/reglas/probar` | `{ archivo, contenidoBase64 }` (XML de DTE, máx. 2 MB). No guarda nada. `{ documentos: [{ clave, tipo, folio, emisor, receptor, items, registros, pendientes: [{ codigo, mensaje, linea, item }], ignorados }], errores }` |

Motivos pendientes: `sin_regla_proveedor`, `sin_instalacion`, `instalacion_ambigua`, `sin_cantidad`,
`cantidad_no_positiva`, `unidad_desconocida`, `unidad_no_aplicable`. Notas de crédito y débito: `nota_sin_referencia`,
`factura_no_recibida`, `factura_en_cola`, `factura_por_asignar`, `nota_sin_coincidencia`, `ajuste_negativo`. En
`/reglas/probar` una nota trae `nota: { corrige, codigoReferencia, efecto }` y no propone registros propios: al procesarla
se aplica a la factura que corrige (CodRef 1 anula, 2 corrige texto, 3 resta o suma cantidades). Historial: entidades `regla_proveedor` y
`regla_instalacion`. Eliminar una instalación usada por reglas → 409 `tiene_reglas`.

## Facturas recibidas (panel de entregas)
Solo admin (sesión).

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/entregas?conexion=&estado=&buscar=&pagina=1&tamano=25` | Lo recibido por las conexiones, de lo más reciente a lo más antiguo (`tamano` máx. 100). `estado`: `por_resolver` (archivo rechazado o alguna factura por asignar o rechazada), `en_cola`, `procesado`, `por_asignar`, `rechazado`, `reemplazado`, `sin_leer`, `archivo_rechazado`; otro valor → 400 `filtro_invalido`. `buscar` coincide con el nombre del archivo, la clave o el folio. `{ total, pagina, tamano, resumen: { todas, por_resolver, … }, entregas: [{ id, conexionId, conexion, archivo, tipoContenido, tamano, estado, errores, recibidaEn, documentos: [{ id, indice, clave, rutEmisor, tipoDte, folio, fechaEmision, estado, motivos, resultado, procesadoEn, registros: [id] }] }] }`. `resumen` cuenta con los filtros de conexión y texto, sin el de estado |
| GET | `/entregas/{id}/archivo` | El archivo tal como llegó, siempre como descarga (`nosniff`). 404 si es de otra organización |
| GET | `/entregas/{id}/diagnostico` | Aplica las reglas actuales al archivo, sin guardar nada (misma respuesta que `/reglas/probar`). 409 `sin_leer` para un PDF |

## Convenciones
- Errores: `{ "codigo": "...", "mensaje": "...", "detalle": [...] }`.
- Paginación: `?pagina=&tamano=`.
- Importaciones y cálculos son asíncronos (cola de trabajos).
- Todo cambio de estado escribe en `log_auditoria`.
