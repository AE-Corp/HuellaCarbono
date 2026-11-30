# Tareas — próximas mejoras

Detalle, criterios de aceptación y dependencias en `tasks/plan.md`.

## Fase 1 — Que una organización nueva pueda usar la app
- [x] T1. Crear períodos desde la app (admin) + pruebas de integración de API (el período automático al crear cuenta ya existía)
- [ ] T2. Auditar creación de registros y cálculo de períodos
- [ ] T0. Actualizar README (migraciones 04–09, pruebas, fuentes de factores)
- [ ] Checkpoint 1: cuenta nueva → período → registro → cálculo → Historial → exportar

## Fase 2 — Control de calidad del inventario
- [ ] Confirmar reglas de revisión y aprobación (decisión del usuario)
- [ ] T3. Flujo borrador → revisado → aprobado (API + pantalla + auditoría)
- [ ] T4. Bloquear / desbloquear período (solo admin, con todo aprobado y calculado)
- [ ] Checkpoint 2: ciclo analista → revisor → admin cierra el período

## Fase 3 — Que el número sea verificable
- [ ] T5. Trazabilidad del factor por registro (endpoint + detalle en la tabla)
- [ ] T6. Factor y fuente en Excel y PDF
- [ ] Checkpoint 3: de cualquier cifra del PDF a la fuente oficial

## Fase 4 — Escala y análisis (detallar tras el checkpoint 3)
- [ ] T7a. Importación CSV: API con validación por fila
- [ ] T7b. Importación CSV: pantalla, plantilla e informe de errores
- [ ] T8. Dashboards por instalación, categoría y serie mensual
