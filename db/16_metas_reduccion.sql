-- Año base y metas de reducción (T9). Las columnas y la tabla existen desde 01_schema.sql; aquí se agregan las
-- restricciones que usa la API: una meta por alcance (o total) y año objetivo, y porcentaje entre 0 y 100.
-- Es idempotente: se puede ejecutar más de una vez. En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/16_metas_reduccion.sql
-- (./iniciar.sh también la aplica en cada arranque.)

-- alcance NULL = meta sobre el total de emisiones (todos los alcances). Dos índices parciales porque un índice
-- único normal no compara los NULL entre sí.
CREATE UNIQUE INDEX IF NOT EXISTS ux_meta_reduccion_alcance
    ON meta_reduccion (organizacion_id, alcance, anio_objetivo) WHERE alcance IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_meta_reduccion_total
    ON meta_reduccion (organizacion_id, anio_objetivo) WHERE alcance IS NULL;

ALTER TABLE meta_reduccion DROP CONSTRAINT IF EXISTS ck_meta_reduccion_porcentaje;
ALTER TABLE meta_reduccion ADD CONSTRAINT ck_meta_reduccion_porcentaje CHECK (porcentaje > 0 AND porcentaje <= 100);
