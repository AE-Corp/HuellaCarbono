# Plan: próximas mejoras de Huella Carbono

Fecha: 30/11/2026. Base: estado del repo en `59bbdbf` y lo que describe `docs/api.md`.

## Diagnóstico

Lo que ya funciona: registro manual y edición de actividad, cálculo con factores oficiales por país y año
(DEFRA + factores nacionales de electricidad), combustión por tipo de combustible, exportación Excel/PDF,
historial de auditoría, usuarios y roles, sesión segura.

Brechas encontradas (comprobadas en el código, no supuestas):

| # | Brecha | Evidencia | Impacto |
|---|---|---|---|
| 1 | No se pueden crear períodos desde la app | `Inventario.tsx:194` pide crearlo "en la base de datos". Corrección (al implementar T1): al registrar una cuenta sí se crea el período del año en curso (`RepoUsuarios.CrearCuentaAsync`) | **Alto**: no se puede crear el año anterior (el que normalmente se reporta) ni un año base. Resuelto en T1 |
| 2 | Crear registros y calcular no quedan auditados | `POST /registros` y `POST /periodos/{id}/calcular` no escriben en `log_auditoria` (`docs/api.md`: "todo cambio de estado escribe en log_auditoria") | El historial tiene huecos justo en las acciones más frecuentes |
| 3 | No existe el flujo borrador → revisado → aprobado | No hay endpoint de transición; el rol *revisor* "por ahora igual que el auditor" (README) | El estado existe en la base pero nadie puede cambiarlo; no hay control de calidad |
| 4 | No se puede cerrar (bloquear) un período | No hay `/periodos/{id}/bloquear` | El bloqueo ya se respeta al editar, pero nadie puede activarlo |
| 5 | No se ve qué factor usó cada registro | El cálculo guarda `factor_id`, pero ninguna pantalla ni exportación lo muestra | Con factores reales de muchas fuentes, el número no es verificable |
| 6 | Ingreso solo uno a uno | `lote_importacion` existe en el esquema, sin endpoints | Inviable con cientos de facturas |
| 7 | Dashboard solo con el total por alcance | Documentados: por instalación, por categoría, serie mensual | Falta análisis para decidir reducciones |
| 8 | README desactualizado | Dice "9 tests" (hay 45), "factores ilustrativos solo para Chile", no menciona `db/04`–`09` | Instalación nueva confusa |

## Grafo de dependencias

```
T1 Períodos ──┬──> T3 Transiciones de estado ──> T4 Bloquear período
              │
T2 Auditoría ─┘   (T3 y T4 escriben en auditoría con el mismo patrón)

T5 Trazabilidad del factor ──> T6 Factor y fuente en Excel/PDF
T7 Importación CSV  (usa la validación de POST /registros y /unidades-aplicables)
T8 Dashboards       (independiente)
T0 README           (independiente; mejor al cerrar la fase 1)
```

## Fase 1 — Que una organización nueva pueda usar la app (prioridad máxima)

### T1. Crear períodos desde la app
- **Qué**: `POST /api/v1/periodos` (solo admin) crea el período de un año para su organización. Al crear una
  cuenta nueva se crea el período del año en curso. En Inventario, si no hay períodos, el admin ve
  "Crear período {año}" en vez del mensaje de la base de datos; con períodos, un botón para agregar otro año.
- **Criterios de aceptación**
  - Una cuenta recién creada entra a Inventario y puede agregar un registro sin tocar la base.
  - Año duplicado → 409 con mensaje claro; año fuera de rango (antes de 1990 o más de 1 año en el futuro) → 400.
  - Analista, revisor y auditor no pueden crear períodos (403) y no ven el botón.
  - La creación queda en `log_auditoria` (entidad `periodo`, acción `crear`).
- **Verificación**: pruebas de API (crear, duplicado, rol sin permiso, aislamiento entre organizaciones);
  flujo manual "crear cuenta → agregar registro → calcular".
- **Archivos**: `InventarioEndpoints.cs` (o `PeriodosEndpoints.cs` nuevo), `AuthEndpoints.cs`, `Inventario.tsx`, `api.ts`.
- **Tamaño**: S/M.

### T2. Completar la auditoría
- **Qué**: crear registro (`crear`, con los datos iniciales) y calcular período (`calcular`, con cantidad de
  registros calculados y sin factor) escriben en `log_auditoria`, en la misma transacción que el cambio.
  Historial muestra ambos tipos.
- **Criterios de aceptación**
  - Cada registro nuevo aparece en Historial con sus valores iniciales.
  - Cada cálculo aparece con quién lo hizo y el resumen.
  - Si la escritura de auditoría falla, el cambio no se guarda (misma transacción).
- **Verificación**: pruebas de API que crean/calculan y consultan `/auditoria`.
- **Archivos**: `InventarioEndpoints.cs`, `ServicioCalculo.cs` (⚠ tiene ediciones tuyas sin commit: coordinar), `Historial.tsx` (etiquetas).
- **Tamaño**: S.

### T0. Actualizar el README
- **Qué**: migraciones `db/04`–`09` y cómo aplicarlas a una base existente, conteo real de pruebas, factores
  oficiales y sus fuentes, Perú pendiente de verificación, roles actualizados.
- **Criterios**: una persona nueva sigue el README y llega a la app funcionando sin preguntar.
- **Tamaño**: XS.

**Checkpoint 1**: crear cuenta nueva → crear período → registrar → calcular → ver todo en Historial → exportar. Revisión humana antes de seguir.

## Fase 2 — Control de calidad del inventario

### T3. Flujo de estados del registro
- **Qué**: `POST /registros/{id}/transicion` con `{ estado }`. Reglas propuestas (confirmar):
  - borrador → revisado: revisor o admin. revisado → aprobado: revisor o admin (no quien creó el registro).
  - revisado/aprobado → borrador (devolver con motivo): revisor o admin.
  - Un registro aprobado no se edita; para cambiarlo se devuelve a borrador.
  - En la tabla: acciones por fila según rol, filtro por estado y contador "N por revisar".
- **Criterios de aceptación**
  - Transición inválida (p. ej. borrador → aprobado) → 409; rol sin permiso → 403; período bloqueado → 409.
  - Cada transición queda auditada con estado anterior y nuevo (y motivo si lo hay).
  - El rol revisor deja de ser "igual que auditor".
- **Verificación**: pruebas de la máquina de estados (tabla de casos) + pruebas de API por rol.
- **Riesgo**: cambia permisos → revisar las reglas con quien use la app antes de implementarlas.
- **Tamaño**: M (puede dividirse en API y pantalla).

### T4. Cerrar (bloquear) un período
- **Qué**: `POST /periodos/{id}/bloquear` (solo admin). Solo se permite si todos los registros están aprobados
  y calculados con cálculo vigente. Desbloquear también solo admin y con motivo, auditado.
- **Criterios de aceptación**
  - Con registros pendientes → 409 indicando cuántos y cuáles.
  - Bloqueado: no se puede crear, editar, transicionar ni recalcular (ya parcialmente aplicado).
  - Excel/PDF muestran "Período cerrado el …".
- **Verificación**: pruebas de API; flujo manual completo.
- **Depende de**: T3.
- **Tamaño**: S/M.

**Checkpoint 2**: ciclo completo analista → revisor → admin cierra el período; Historial refleja cada paso.

## Fase 3 — Que el número sea verificable

### T5. Trazabilidad del factor por registro
- **Qué**: `GET /registros/{id}/trazabilidad` → factor usado (descripción, región, unidad, valor), fuente
  (nombre, año, versión, enlace), cantidad normalizada, kg CO2e y fecha del cálculo. En la tabla de
  registros, un botón "¿De dónde sale?" abre ese detalle.
- **Criterios**: cada registro calculado muestra factor y fuente con enlace al documento oficial; los de Perú
  se ven marcados como "sin verificar".
- **Tamaño**: S/M.

### T6. Factor y fuente en las exportaciones
- **Qué**: columnas "Factor" y "Fuente" en la hoja Registros del Excel; anexo "Fuentes de los factores" en el PDF.
- **Depende de**: T5 (misma consulta).
- **Tamaño**: S.

**Checkpoint 3**: un auditor puede ir de cualquier cifra del PDF a la fuente oficial.

## Fase 4 — Escala y análisis (planificar en detalle después del checkpoint 3)

### T7. Importación masiva por CSV
Plantilla descargable, carga del archivo, validación fila por fila con las mismas reglas del formulario
(incluidas unidades aplicables por país/fecha), informe de errores descargable, todo o nada por lote. Tamaño L:
dividir en (a) API con validación síncrona y (b) pantalla.

### T8. Dashboards
Por instalación, por categoría y serie mensual del período. Tamaño M.

## Fuera de este plan (backlog)
- Factor oficial de electricidad de Perú (MINAM) para reemplazar el valor sin verificar.
- Factores por gasto (Alcance 3, USD): requiere elegir sector por compra (p. ej. EPA USEEIO).
- Método basado en mercado para Alcance 2 (garantías de origen, comercializadora en España).
- Eliminar registros en borrador; evidencias adjuntas; metas de reducción y año base; 2FA y recuperación por correo.

## Riesgos y decisiones abiertas
- **Reglas de T3** (quién revisa y aprueba): son decisiones de negocio; necesitan tu confirmación.
- **Ediciones sin commit** en `Arranque.cs`, `Modelos.cs`, `ServicioCalculo.cs`, `BarraCuenta.tsx`: T2 toca
  `ServicioCalculo.cs`; conviene commitearlas o descartarlas antes.
- **No hay pruebas de API con base de datos**: hoy solo se prueban el motor y las exportaciones. T1–T4 cambian
  permisos y datos; propongo agregar en T1 un proyecto de pruebas de integración (PostgreSQL de prueba) y
  reutilizarlo en el resto.
