-- Reglas con las que el administrador indica cómo convertir las facturas de cada proveedor en registros de
-- actividad: categoría e ítem (regla_proveedor) e instalación (regla_instalacion). Spec: SPEC-reglas-asignacion.md
-- Es idempotente: se puede ejecutar más de una vez. En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/14_reglas_asignacion.sql
-- (./iniciar.sh también la aplica en cada arranque.)

CREATE TABLE IF NOT EXISTS regla_proveedor (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    rut_emisor      TEXT NOT NULL,                 -- normalizado: 12345678-K
    nombre          TEXT,                          -- informativo (razón social)
    item_contiene   TEXT NOT NULL DEFAULT '',      -- sin tildes ni mayúsculas; '' = cualquier ítem
    categoria_id    SMALLINT NOT NULL REFERENCES categoria_emision(id),
    unidad          TEXT,                          -- se usa solo si el ítem no trae una unidad reconocible
    instalacion_id  BIGINT REFERENCES instalacion(id),
    creado_por      BIGINT NOT NULL REFERENCES usuario(id),
    creado_en       TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (organizacion_id, rut_emisor, item_contiene)
);

CREATE TABLE IF NOT EXISTS regla_instalacion (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    -- codigo_cliente = CdgIntRecep del DTE; direccion = DirRecep; item = NmbItem + DscItem
    campo           TEXT NOT NULL CHECK (campo IN ('codigo_cliente', 'direccion', 'item')),
    valor           TEXT NOT NULL,                 -- normalizado
    rut_emisor      TEXT NOT NULL DEFAULT '',      -- '' = cualquier proveedor
    instalacion_id  BIGINT NOT NULL REFERENCES instalacion(id),
    creado_por      BIGINT NOT NULL REFERENCES usuario(id),
    creado_en       TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (organizacion_id, campo, valor, rut_emisor)
);
