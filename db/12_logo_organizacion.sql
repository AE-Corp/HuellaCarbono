-- Logo de la organización: una imagen PNG, JPEG o WebP de hasta 512 KB guardada en la misma base,
-- para no depender de un almacenamiento de archivos aparte. Es idempotente: se puede ejecutar más de una vez.
-- En una base nueva se aplica sola (docker compose). En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/12_logo_organizacion.sql
-- (./iniciar.sh también la aplica en cada arranque.)

ALTER TABLE organizacion ADD COLUMN IF NOT EXISTS logo             BYTEA;
ALTER TABLE organizacion ADD COLUMN IF NOT EXISTS logo_tipo        TEXT
    CHECK (logo_tipo IN ('image/png', 'image/jpeg', 'image/webp'));
-- Cambia con cada logo nuevo: la web lo usa en la URL para que el navegador no muestre el anterior.
ALTER TABLE organizacion ADD COLUMN IF NOT EXISTS logo_actualizado TIMESTAMPTZ;
