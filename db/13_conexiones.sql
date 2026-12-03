-- Conexiones: herramientas externas (ERP, CRM, scripts, Zapier/Make/n8n) autorizadas a enviar datos a una
-- organización con una llave secreta. Es idempotente: se puede ejecutar más de una vez.
-- En una base nueva se aplica sola (docker compose). En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/13_conexiones.sql
-- (./iniciar.sh también la aplica en cada arranque.) Spec: SPEC-conexiones.md

-- Cada conexión actúa con un usuario técnico propio (rol 'conexion'), que no puede iniciar sesión:
-- así los registros y el historial muestran la conexión como autor.
ALTER TYPE rol_usuario ADD VALUE IF NOT EXISTS 'conexion';

CREATE TABLE IF NOT EXISTS conexion (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    usuario_id      BIGINT NOT NULL UNIQUE REFERENCES usuario(id),
    nombre          TEXT NOT NULL,
    -- Solo se guardan el inicio de la llave (para reconocerla) y su SHA-256: la llave nunca.
    prefijo_llave   TEXT NOT NULL,
    hash_llave      TEXT NOT NULL UNIQUE,
    activa          BOOLEAN NOT NULL DEFAULT TRUE,
    creada_por      BIGINT NOT NULL REFERENCES usuario(id),
    creado_en       TIMESTAMPTZ NOT NULL DEFAULT now(),
    ultimo_uso      TIMESTAMPTZ,
    revocada_en     TIMESTAMPTZ
);

-- El nombre no se repite entre las conexiones activas de una organización.
CREATE UNIQUE INDEX IF NOT EXISTS ux_conexion_nombre ON conexion (organizacion_id, lower(nombre)) WHERE activa;
CREATE INDEX IF NOT EXISTS ix_conexion_organizacion ON conexion (organizacion_id);
