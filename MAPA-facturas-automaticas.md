# Mapa de módulos: Facturas automáticas

Aprobado el 03/12/2026. Este mapa es el índice de los módulos de la iniciativa. Los ids no se renombran.

## Objetivo
Que cualquier herramienta (ERP, CRM, base de datos, carpeta compartida vía Zapier/Make/n8n/Power Automate)
envíe sus facturas a la app y que, sin intervención humana, cada factura nueva o actualizada quede como
registro de actividad calculado y auditado. Conectar una herramienta debe ser copiar una URL y una llave.

## Decisiones tomadas
| Tema | Decisión |
|---|---|
| Dirección | La herramienta nos envía (webhook de entrada). La app no guarda credenciales ajenas |
| Contenido | El documento de la factura. Fase 1: XML de DTE del SII (Chile). Los PDF se reciben y guardan, pero no se leen todavía |
| Proceso | Crear o actualizar el registro (por emisor + folio), calcularlo y auditarlo |
| Conflictos | Registro aprobado o período cerrado → se rechaza con motivo claro y queda en la lista de entregas |
| Asignación | Reglas del admin (RUT proveedor → categoría; N.º cliente/medidor o texto → instalación). Sin regla → «por asignar» |
| Ejecución | Síncrona: la herramienta recibe el resultado en la respuesta |
| Documento | Se guarda en la base y queda como evidencia del registro |

## Módulos

| Id | Responsabilidad | Depende de | Estado |
|---|---|---|---|
| `conexiones` | Conexiones por organización: URL + llave secreta (se muestra una vez, se guarda en hash), rotar, revocar, autenticación por llave y límite de envíos | — | implementado |
| `lector-dte` | Biblioteca pura: XML DTE → emisor, receptor, tipo, folio, fechas e ítems con cantidad y unidad | — | implementado (muestras generadas; las reales quedan para más adelante) |
| `reglas-asignacion` | Reglas del admin para deducir categoría, unidad e instalación de una factura (API + pantalla) | — | implementado |
| `recepcion-facturas` | `POST /entrada/facturas`: recibe el archivo, evita duplicados por hash, guarda el documento y la entrega con su estado | `conexiones` | implementado |
| `procesamiento-automatico` | Lee, asigna, crea/actualiza el registro, calcula, audita; rechaza conflictos; deja «por asignar» lo que no tiene regla | `recepcion-facturas`, `lector-dte`, `reglas-asignacion` | implementado (05/12/2026) |
| `panel-entregas` | Pantalla del admin: copiar URL/llave con ejemplos (curl, n8n, Make, Power Automate), lista de entregas, resolver «por asignar» | `conexiones`, `procesamiento-automatico` | implementado (06/12/2026): «Facturas recibidas» (`#/entregas`, `EntregasEndpoints.cs`) y el estado por conexión (`SPEC-estado-conexiones.md`) |

**Orden de construcción:** `conexiones`, `lector-dte`, `reglas-asignacion` (en paralelo) → `recepcion-facturas`
→ `procesamiento-automatico` → `panel-entregas`.

## Preguntas de la iniciativa (resueltas)
- Notas de crédito y débito (DTE 61/56, 112/111): **se aplican solas** a la factura que corrigen (decisión del
  06/12/2026, `AplicacionNotas.cs`, migración `db/22`). Según `CodRef`: 1 anula el documento referido (sus registros
  se eliminan; una nota que anula otra nota la deja sin efecto); 2 corrige texto (sin cambios); 3 corrige montos: las
  cantidades de sus ítems se restan (crédito) o suman (débito) al registro de la factura con la misma categoría,
  instalación y unidad. Una nota que llega antes que su factura espera y se aplica cuando llega. Queda «por asignar»
  si no indica qué corrige, si descuenta algo que la factura no tiene o si dejaría el consumo negativo.
- Muestras reales de XML DTE de los proveedores: **no se harán por ahora** (decisión del 06/12/2026); `lector-dte`
  sigue probado con muestras generadas.
- Factura con varios ítems de consumo: un registro por categoría, instalación y unidad (como `MotorAsignacion`).
