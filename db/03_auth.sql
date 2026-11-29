-- Autenticación y usuarios. Es idempotente: se puede ejecutar más de una vez.
-- En una base nueva se aplica sola (docker compose). En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/03_auth.sql

ALTER TABLE usuario
    ADD COLUMN IF NOT EXISTS nombre             TEXT        NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS activo             BOOLEAN     NOT NULL DEFAULT TRUE,
    ADD COLUMN IF NOT EXISTS debe_cambiar_clave BOOLEAN     NOT NULL DEFAULT FALSE,
    ADD COLUMN IF NOT EXISTS intentos_fallidos  SMALLINT    NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS bloqueado_hasta    TIMESTAMPTZ,
    ADD COLUMN IF NOT EXISTS version_sesion     INT         NOT NULL DEFAULT 1,  -- al subirla se cierran las sesiones abiertas
    ADD COLUMN IF NOT EXISTS ultimo_acceso      TIMESTAMPTZ,
    ADD COLUMN IF NOT EXISTS creado_en          TIMESTAMPTZ NOT NULL DEFAULT now();

-- El correo es único sin distinguir mayúsculas
CREATE UNIQUE INDEX IF NOT EXISTS ux_usuario_email_lower ON usuario (lower(email));

CREATE INDEX IF NOT EXISTS ix_instalacion_org ON instalacion (organizacion_id);
CREATE INDEX IF NOT EXISTS ix_periodo_org     ON periodo_reporte (organizacion_id);

UPDATE usuario SET nombre = 'Usuario demo' WHERE email = 'demo@local' AND nombre = '';
