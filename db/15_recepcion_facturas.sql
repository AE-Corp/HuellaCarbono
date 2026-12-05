-- Entregas: cada archivo que una herramienta conectada envía a POST /entrada/facturas, con el original intacto
-- (evidencia) y los DTE que traía, listos para procesar. Spec: SPEC-recepcion-facturas.md
-- Es idempotente: se puede ejecutar más de una vez. En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/15_recepcion_facturas.sql
-- (./iniciar.sh también la aplica en cada arranque.)

CREATE TABLE IF NOT EXISTS entrega (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    conexion_id     BIGINT NOT NULL REFERENCES conexion(id),   -- qué herramienta lo envió
    archivo         TEXT NOT NULL,
    tipo_contenido  TEXT NOT NULL,
    tamano          INT NOT NULL,
    hash_sha256     TEXT NOT NULL,                             -- hex en minúsculas
    contenido       BYTEA NOT NULL,                            -- el archivo original, sin modificar
    estado          TEXT NOT NULL CHECK (estado IN ('recibida', 'sin_leer', 'rechazada')),
    errores         JSONB NOT NULL DEFAULT '[]',
    recibida_en     TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (organizacion_id, hash_sha256)                      -- un reintento no duplica la entrega
);

CREATE TABLE IF NOT EXISTS entrega_documento (
    id              BIGSERIAL PRIMARY KEY,
    entrega_id      BIGINT NOT NULL REFERENCES entrega(id),
    indice          INT NOT NULL,                              -- posición del DTE en el archivo, desde 0
    clave           TEXT NOT NULL,                             -- RUT emisor/tipo/folio
    rut_emisor      TEXT NOT NULL,
    tipo_dte        SMALLINT NOT NULL,
    folio           BIGINT NOT NULL,
    fecha_emision   DATE NOT NULL,
    estado          TEXT NOT NULL DEFAULT 'pendiente',         -- los demás estados los define procesamiento-automatico
    UNIQUE (entrega_id, indice)
);

CREATE INDEX IF NOT EXISTS ix_entrega_documento_clave ON entrega_documento (clave);
CREATE INDEX IF NOT EXISTS ix_entrega_org_fecha ON entrega (organizacion_id, recibida_en DESC);
