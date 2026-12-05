-- Evidencias adjuntas a un registro (facturas, boletas, fotos de medidores, XML de DTE). La tabla existe desde
-- 01_schema.sql pensada para un almacenamiento externo (ruta_storage); como el logo y las facturas recibidas,
-- el archivo se guarda en la base (contenido), con su tipo detectado por el contenido y su hash SHA-256.
-- Es idempotente: se puede ejecutar más de una vez. En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/17_evidencias.sql
-- (./iniciar.sh también la aplica en cada arranque.)

ALTER TABLE evidencia ADD COLUMN IF NOT EXISTS tipo_contenido TEXT;
ALTER TABLE evidencia ADD COLUMN IF NOT EXISTS tamano INT;
ALTER TABLE evidencia ADD COLUMN IF NOT EXISTS contenido BYTEA;
ALTER TABLE evidencia ADD COLUMN IF NOT EXISTS subido_por BIGINT REFERENCES usuario(id);
ALTER TABLE evidencia ALTER COLUMN ruta_storage DROP NOT NULL;

-- El archivo está en la base o en un almacenamiento externo, nunca en ninguno.
ALTER TABLE evidencia DROP CONSTRAINT IF EXISTS ck_evidencia_almacenamiento;
ALTER TABLE evidencia ADD CONSTRAINT ck_evidencia_almacenamiento CHECK (contenido IS NOT NULL OR ruta_storage IS NOT NULL);

CREATE INDEX IF NOT EXISTS ix_evidencia_registro ON evidencia (registro_id);
-- El mismo archivo no se adjunta dos veces al mismo registro.
CREATE UNIQUE INDEX IF NOT EXISTS ux_evidencia_registro_hash ON evidencia (registro_id, hash_sha256);
