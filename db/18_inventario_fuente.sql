-- Inventario que informa cada fuente externa (POST /entrada/inventario): la lista de documentos que tiene, para
-- comparar con lo que recibió Huella y mostrar el estado de sincronización. Spec: SPEC-estado-conexiones.md
-- Es idempotente: se puede ejecutar más de una vez. En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/18_inventario_fuente.sql
-- (./iniciar.sh también la aplica en cada arranque.)

CREATE TABLE IF NOT EXISTS inventario_fuente (
    conexion_id  BIGINT PRIMARY KEY REFERENCES conexion(id),
    informado_en TIMESTAMPTZ NOT NULL DEFAULT now(),
    total        INT NOT NULL
);

-- Cada informe reemplaza por completo los documentos de la conexión.
CREATE TABLE IF NOT EXISTS inventario_documento (
    conexion_id BIGINT NOT NULL REFERENCES inventario_fuente(conexion_id) ON DELETE CASCADE,
    clave       TEXT NOT NULL,                 -- RUT emisor/tipo/folio, como entrega_documento.clave
    hash_sha256 TEXT,                          -- del archivo en la fuente; null = solo se compara por clave
    PRIMARY KEY (conexion_id, clave)
);

-- Últimas entregas y totales por conexión (panel de estado).
CREATE INDEX IF NOT EXISTS ix_entrega_conexion ON entrega (conexion_id, id DESC);
