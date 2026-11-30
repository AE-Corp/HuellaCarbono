-- Índices para consultar el historial de auditoría. Es idempotente: se puede ejecutar más de una vez.
-- En una base nueva se aplica sola (docker compose). En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/04_auditoria.sql

CREATE INDEX IF NOT EXISTS ix_auditoria_usuario_fecha ON log_auditoria (usuario_id, creado_en DESC);
CREATE INDEX IF NOT EXISTS ix_auditoria_entidad       ON log_auditoria (entidad, entidad_id, creado_en DESC);
