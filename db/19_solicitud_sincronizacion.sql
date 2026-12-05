-- Solicitudes de sincronización: el botón «Sincronizar» de «Conexiones» deja una solicitud pendiente; la
-- herramienta la toma al consultar (POST /entrada/solicitud/tomar), envía lo pendiente y avisa el resultado.
-- Huella no se conecta a la fuente: la herramienta pregunta. Spec: SPEC-estado-conexiones.md
-- Es idempotente: se puede ejecutar más de una vez. En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/19_solicitud_sincronizacion.sql
-- (./iniciar.sh también la aplica en cada arranque.)

CREATE TABLE IF NOT EXISTS solicitud_sincronizacion (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    conexion_id     BIGINT NOT NULL REFERENCES conexion(id),
    solicitada_por  BIGINT NOT NULL REFERENCES usuario(id),
    solicitada_en   TIMESTAMPTZ NOT NULL DEFAULT now(),
    estado          TEXT NOT NULL DEFAULT 'pendiente'
                    CHECK (estado IN ('pendiente', 'en_curso', 'completada', 'fallida', 'vencida')),
    tomada_en       TIMESTAMPTZ,
    terminada_en    TIMESTAMPTZ,
    mensaje         TEXT                                   -- lo que informa la herramienta (o el motivo del vencimiento)
);

-- Una sola solicitud abierta por conexión: apretar el botón dos veces no encola dos sincronizaciones.
CREATE UNIQUE INDEX IF NOT EXISTS ux_solicitud_abierta ON solicitud_sincronizacion (conexion_id)
    WHERE estado IN ('pendiente', 'en_curso');
CREATE INDEX IF NOT EXISTS ix_solicitud_conexion ON solicitud_sincronizacion (conexion_id, id DESC);
