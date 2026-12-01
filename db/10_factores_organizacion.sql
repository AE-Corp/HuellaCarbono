-- Factores de emisión propios de una organización. Es idempotente: se puede ejecutar más de una vez.
-- En una base nueva se aplica sola (docker compose). En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/10_factores_organizacion.sql
--
-- organizacion_id NULL = catálogo común (lo ven y usan todas las organizaciones, solo lectura en la app).
-- organizacion_id con valor = factor propio: solo lo ve y lo usa esa organización, y al calcular tiene
-- prioridad sobre el catálogo común (p. ej. el factor que informa su proveedor eléctrico).

ALTER TABLE factor_emision ADD COLUMN IF NOT EXISTS organizacion_id BIGINT REFERENCES organizacion(id);

CREATE INDEX IF NOT EXISTS ix_factor_organizacion ON factor_emision (organizacion_id);

-- Evita cargar dos veces el mismo factor propio (misma categoría, unidad, región y fecha de inicio).
CREATE UNIQUE INDEX IF NOT EXISTS ux_factor_propio ON factor_emision
    (organizacion_id, categoria_id, lower(unidad_actividad), coalesce(region, ''), vigente_desde)
    WHERE organizacion_id IS NOT NULL;
