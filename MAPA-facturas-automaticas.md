# Mapa de módulos: Facturas automáticas

Aprobado el 03/12/2026. Este mapa es el índice de las specs de la iniciativa: cada módulo tiene su
`SPEC-<id>.md` en la raíz. Los ids no se renombran.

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

| Id | Responsabilidad | Depende de | Spec |
|---|---|---|---|
| `conexiones` | Conexiones por organización: URL + llave secreta (se muestra una vez, se guarda en hash), rotar, revocar, autenticación por llave y límite de envíos | — | `SPEC-conexiones.md` (implementado) |
| `lector-dte` | Biblioteca pura: XML DTE → emisor, receptor, tipo, folio, fechas e ítems con cantidad y unidad | — | `SPEC-lector-dte.md` (implementado; faltan muestras reales) |
| `reglas-asignacion` | Reglas del admin para deducir categoría, unidad e instalación de una factura (API + pantalla) | — | `SPEC-reglas-asignacion.md` (implementado) |
| `recepcion-facturas` | `POST /entrada/facturas`: recibe el archivo, evita duplicados por hash, guarda el documento y la entrega con su estado | `conexiones` | `SPEC-recepcion-facturas.md` (implementado) |
| `procesamiento-automatico` | Lee, asigna, crea/actualiza el registro, calcula, audita; rechaza conflictos; deja «por asignar» lo que no tiene regla | `recepcion-facturas`, `lector-dte`, `reglas-asignacion` | implementado sin spec (05/12/2026): `ServicioProcesamiento`, `db/21_procesamiento_facturas.sql` |
| `panel-entregas` | Pantalla del admin: copiar URL/llave con ejemplos (curl, n8n, Make, Power Automate), lista de entregas, resolver «por asignar» | `conexiones`, `procesamiento-automatico` | pendiente |

**Orden de construcción:** `conexiones`, `lector-dte`, `reglas-asignacion` (en paralelo) → `recepcion-facturas`
→ `procesamiento-automatico` → `panel-entregas`.

## Preguntas abiertas de la iniciativa
- Notas de crédito y débito (DTE 61/56): por ahora quedan «por asignar» con el folio que corrigen (ajuste manual).
- Muestras reales de XML DTE de los proveedores (electricidad, combustible, gas) para `lector-dte`.
- Factura con varios ítems de consumo: un registro por categoría, instalación y unidad (como `MotorAsignacion`).
