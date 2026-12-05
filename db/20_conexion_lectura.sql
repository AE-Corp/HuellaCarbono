-- Conexiones de tipo «lectura»: Huella lee las facturas de una base PostgreSQL del cliente (vista de columnas
-- fijas, usuario de solo lectura) sin agente del lado del cliente. Spec: SPEC-conexion-lectura.md
-- Es idempotente: se puede ejecutar más de una vez. En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/20_conexion_lectura.sql
-- (./iniciar.sh también la aplica en cada arranque.)

ALTER TABLE conexion ADD COLUMN IF NOT EXISTS tipo TEXT NOT NULL DEFAULT 'envio';
DO $$ BEGIN
    ALTER TABLE conexion ADD CONSTRAINT conexion_tipo_check CHECK (tipo IN ('envio', 'lectura'));
EXCEPTION WHEN duplicate_object THEN NULL; END $$;
-- Una conexión de lectura no tiene llave: Huella es la que se conecta.
ALTER TABLE conexion ALTER COLUMN hash_llave DROP NOT NULL;
ALTER TABLE conexion ALTER COLUMN prefijo_llave DROP NOT NULL;

CREATE TABLE IF NOT EXISTS conexion_lectura (
    conexion_id          BIGINT PRIMARY KEY REFERENCES conexion(id),
    host                 TEXT NOT NULL,
    puerto               INT NOT NULL DEFAULT 5432,
    base_datos           TEXT NOT NULL,
    usuario              TEXT NOT NULL,
    clave_cifrada        TEXT NOT NULL,              -- ASP.NET Data Protection; nunca en claro
    vista                TEXT NOT NULL DEFAULT 'huella_facturas',
    intervalo_minutos    INT NOT NULL DEFAULT 60 CHECK (intervalo_minutos BETWEEN 15 AND 1440),
    ultima_lectura_en    TIMESTAMPTZ,                -- última lectura correcta
    ultimo_intento_en    TIMESTAMPTZ,                -- correcta o no
    ultimo_resultado     TEXT,
    ultimo_error         TEXT,                       -- sin la cadena de conexión
    siguiente_lectura_en TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_conexion_lectura_siguiente ON conexion_lectura (siguiente_lectura_en);
