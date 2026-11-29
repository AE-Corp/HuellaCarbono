-- Esquema PostgreSQL: plataforma de huella de carbono (GHG Protocol)

CREATE TYPE alcance AS ENUM ('1', '2', '3');
CREATE TYPE estado_registro AS ENUM ('borrador', 'revisado', 'aprobado', 'bloqueado');
CREATE TYPE metodo_alcance2 AS ENUM ('ubicacion', 'mercado');
CREATE TYPE nivel_calidad AS ENUM ('gasto', 'actividad', 'proveedor');
CREATE TYPE rol_usuario AS ENUM ('admin', 'analista', 'revisor', 'auditor');

CREATE TABLE organizacion (
    id              BIGSERIAL PRIMARY KEY,
    nombre          TEXT NOT NULL,
    pais            CHAR(2) NOT NULL,
    enfoque_limite  TEXT NOT NULL CHECK (enfoque_limite IN ('control_operacional','control_financiero','participacion')),
    anio_base       SMALLINT
);

CREATE TABLE instalacion (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    nombre          TEXT NOT NULL,
    tipo            TEXT,            -- planta, oficina, bodega, flota
    pais            CHAR(2) NOT NULL,
    region          TEXT,
    centro_costo    TEXT
);

CREATE TABLE usuario (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    email           TEXT NOT NULL UNIQUE,
    hash_clave      TEXT NOT NULL,
    rol             rol_usuario NOT NULL
);

CREATE TABLE periodo_reporte (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    anio            SMALLINT NOT NULL,
    bloqueado       BOOLEAN NOT NULL DEFAULT FALSE,   -- impide editar datos del período
    UNIQUE (organizacion_id, anio)
);

CREATE TABLE proveedor (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    nombre          TEXT NOT NULL,
    identificador   TEXT,            -- RUT / tax id
    sector          TEXT
);

CREATE TABLE categoria_emision (
    id              SMALLSERIAL PRIMARY KEY,
    alcance         alcance NOT NULL,
    codigo          TEXT NOT NULL UNIQUE,   -- ej: 'S1_COMB_FIJA', 'S2_ELEC', 'S3_C1'
    nombre          TEXT NOT NULL
);

CREATE TABLE fuente_factor (
    id              SMALLSERIAL PRIMARY KEY,
    nombre          TEXT NOT NULL,          -- DEFRA, IPCC, GHG Protocol, red eléctrica nacional
    anio            SMALLINT NOT NULL,
    version         TEXT NOT NULL,
    url             TEXT,
    UNIQUE (nombre, anio, version)
);

CREATE TABLE factor_emision (
    id              BIGSERIAL PRIMARY KEY,
    fuente_id       SMALLINT NOT NULL REFERENCES fuente_factor(id),
    categoria_id    SMALLINT NOT NULL REFERENCES categoria_emision(id),
    descripcion     TEXT NOT NULL,          -- ej: 'Diésel', 'Electricidad red SEN'
    region          TEXT,
    unidad_actividad TEXT NOT NULL,         -- litro, kWh, km, tonelada, USD
    kg_co2          NUMERIC(18,8) NOT NULL DEFAULT 0,
    kg_ch4          NUMERIC(18,8) NOT NULL DEFAULT 0,
    kg_n2o          NUMERIC(18,8) NOT NULL DEFAULT 0,
    kg_co2e         NUMERIC(18,8) NOT NULL, -- total ya convertido con GWP
    vigente_desde   DATE NOT NULL,
    vigente_hasta   DATE
);

CREATE TABLE gwp (
    gas             TEXT NOT NULL,          -- CH4, N2O
    horizonte       SMALLINT NOT NULL,      -- 100
    fuente          TEXT NOT NULL,          -- AR5, AR6
    valor           NUMERIC(10,2) NOT NULL,
    PRIMARY KEY (gas, horizonte, fuente)
);

CREATE TABLE lote_importacion (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    usuario_id      BIGINT NOT NULL REFERENCES usuario(id),
    archivo         TEXT NOT NULL,
    hash_archivo    TEXT NOT NULL,          -- evita cargar dos veces el mismo archivo
    filas_total     INT,
    filas_error     INT,
    creado_en       TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (organizacion_id, hash_archivo)
);

CREATE TABLE registro_actividad (
    id              BIGSERIAL PRIMARY KEY,
    instalacion_id  BIGINT NOT NULL REFERENCES instalacion(id),
    periodo_id      BIGINT NOT NULL REFERENCES periodo_reporte(id),
    categoria_id    SMALLINT NOT NULL REFERENCES categoria_emision(id),
    proveedor_id    BIGINT REFERENCES proveedor(id),
    lote_id         BIGINT REFERENCES lote_importacion(id),
    fecha_inicio    DATE NOT NULL,
    fecha_fin       DATE NOT NULL,
    cantidad        NUMERIC(18,4) NOT NULL,
    unidad          TEXT NOT NULL,
    nivel_calidad   nivel_calidad NOT NULL DEFAULT 'actividad',
    referencia_doc  TEXT,                   -- N° de factura
    estado          estado_registro NOT NULL DEFAULT 'borrador',
    creado_por      BIGINT NOT NULL REFERENCES usuario(id),
    creado_en       TIMESTAMPTZ NOT NULL DEFAULT now(),
    CHECK (fecha_fin >= fecha_inicio),
    -- detección de duplicados
    UNIQUE (instalacion_id, categoria_id, proveedor_id, referencia_doc, fecha_inicio)
);
CREATE INDEX ix_registro_periodo ON registro_actividad (periodo_id, instalacion_id, categoria_id);

CREATE TABLE evidencia (
    id              BIGSERIAL PRIMARY KEY,
    registro_id     BIGINT NOT NULL REFERENCES registro_actividad(id),
    nombre_archivo  TEXT NOT NULL,
    ruta_storage    TEXT NOT NULL,
    hash_sha256     TEXT NOT NULL,
    subido_en       TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- Cada cálculo guarda factor y versión usados: reproducible y auditable
CREATE TABLE calculo_emision (
    id              BIGSERIAL PRIMARY KEY,
    registro_id     BIGINT NOT NULL REFERENCES registro_actividad(id),
    factor_id       BIGINT NOT NULL REFERENCES factor_emision(id),
    metodo_alcance2 metodo_alcance2,        -- solo aplica a Alcance 2
    cantidad_normalizada NUMERIC(18,4) NOT NULL,  -- tras conversión de unidades
    kg_co2e         NUMERIC(18,4) NOT NULL,
    calculado_en    TIMESTAMPTZ NOT NULL DEFAULT now(),
    vigente         BOOLEAN NOT NULL DEFAULT TRUE  -- al recalcular, el anterior pasa a FALSE
);
CREATE INDEX ix_calculo_registro ON calculo_emision (registro_id) WHERE vigente;

CREATE TABLE conversion_unidad (
    desde           TEXT NOT NULL,
    hacia           TEXT NOT NULL,
    factor          NUMERIC(18,8) NOT NULL,
    PRIMARY KEY (desde, hacia)
);

CREATE TABLE log_auditoria (
    id              BIGSERIAL PRIMARY KEY,
    usuario_id      BIGINT REFERENCES usuario(id),
    entidad         TEXT NOT NULL,
    entidad_id      BIGINT NOT NULL,
    accion          TEXT NOT NULL,          -- crear, editar, aprobar, bloquear
    antes           JSONB,
    despues         JSONB,
    creado_en       TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE meta_reduccion (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    alcance         alcance,
    anio_objetivo   SMALLINT NOT NULL,
    porcentaje      NUMERIC(5,2) NOT NULL   -- reducción respecto al año base
);
