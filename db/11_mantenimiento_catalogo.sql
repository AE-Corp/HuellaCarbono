-- Funciones para mantener el catálogo común de factores (organizacion_id NULL), que la app no deja editar
-- porque lo comparten todas las organizaciones. Es idempotente: se puede ejecutar más de una vez.
-- En una base nueva se aplica sola (docker compose). En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/11_mantenimiento_catalogo.sql
-- Guía y ejemplos: docs/catalogo-comun.md
--
-- Dos casos:
--   nueva_version_factor_comun: el valor cambió desde una fecha (p. ej. el factor de red del año nuevo).
--       Cierra la vigencia del factor anterior y agrega uno nuevo. Lo ya calculado antes de esa fecha no cambia.
--   corregir_factor_comun: el valor estaba mal desde el principio. Lo reemplaza en el mismo factor.
--
-- Ambas protegen los períodos cerrados (sus cifras deben seguir apuntando al factor con que se calcularon)
-- y anulan los cálculos vigentes afectados en períodos abiertos: hay que volver a calcular esos períodos.
--
-- Desglose por gas: si un factor tiene kg_co2, kg_ch4 o kg_n2o distintos de cero, el motor calcula con ellos
-- e ignora kg_co2e (MotorCalculo.KgCo2ePorUnidad). Por eso el desglose no se copia: si no se indica, queda en
-- cero y manda kg_co2e. Si se indica, debe ser coherente con kg_co2e.

CREATE OR REPLACE FUNCTION nueva_version_factor_comun(
    p_factor_id   BIGINT,
    p_kg_co2e     NUMERIC,
    p_desde       DATE,
    p_fuente_id   SMALLINT DEFAULT NULL,   -- NULL = la misma fuente del factor anterior
    p_descripcion TEXT     DEFAULT NULL,   -- NULL = la misma descripción
    p_kg_co2      NUMERIC  DEFAULT 0,
    p_kg_ch4      NUMERIC  DEFAULT 0,
    p_kg_n2o      NUMERIC  DEFAULT 0)
RETURNS BIGINT
LANGUAGE plpgsql AS $$
DECLARE
    f         factor_emision%ROWTYPE;
    nuevo_id  BIGINT;
    anulados  INT;
BEGIN
    SELECT * INTO f FROM factor_emision WHERE id = p_factor_id FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'El factor % no existe.', p_factor_id;
    END IF;
    IF f.organizacion_id IS NOT NULL THEN
        RAISE EXCEPTION 'El factor % es propio de una organización: se edita desde la app.', p_factor_id;
    END IF;
    IF p_kg_co2e IS NULL OR p_kg_co2e <= 0 THEN
        RAISE EXCEPTION 'kg_co2e debe ser mayor que cero.';
    END IF;
    IF p_desde IS NULL OR p_desde <= f.vigente_desde THEN
        RAISE EXCEPTION 'La nueva versión debe empezar después del %, cuando empieza la actual.', f.vigente_desde;
    END IF;

    -- Evita duplicar la versión si el script se ejecuta dos veces.
    IF EXISTS (
        SELECT 1 FROM factor_emision x
        WHERE x.organizacion_id IS NULL AND x.id <> f.id
          AND x.categoria_id = f.categoria_id
          AND lower(x.unidad_actividad) = lower(f.unidad_actividad)
          AND x.region IS NOT DISTINCT FROM f.region
          AND x.vigente_desde >= p_desde
    ) THEN
        RAISE EXCEPTION 'Ya hay una versión de este factor (categoría %, región %, unidad %) desde el % o después.',
            f.categoria_id, coalesce(f.region, 'todas'), f.unidad_actividad, p_desde;
    END IF;

    -- Un período cerrado con registros desde esa fecha quedaría apuntando a un factor que ya no rige en ellos.
    IF EXISTS (
        SELECT 1 FROM calculo_emision ce
        JOIN registro_actividad r ON r.id = ce.registro_id
        JOIN periodo_reporte p ON p.id = r.periodo_id
        WHERE ce.factor_id = f.id AND p.bloqueado AND r.fecha_inicio >= p_desde
    ) THEN
        RAISE EXCEPTION 'El factor % se usó desde el % en períodos cerrados. Reábrelos o usa una fecha posterior.',
            p_factor_id, p_desde;
    END IF;

    -- La versión anterior rige hasta el día antes; la nueva hereda el término que tenía la anterior (si lo había).
    INSERT INTO factor_emision (fuente_id, categoria_id, descripcion, region, unidad_actividad,
                                kg_co2e, kg_co2, kg_ch4, kg_n2o, vigente_desde, vigente_hasta)
    VALUES (coalesce(p_fuente_id, f.fuente_id), f.categoria_id, coalesce(p_descripcion, f.descripcion), f.region,
            f.unidad_actividad, p_kg_co2e, p_kg_co2, p_kg_ch4, p_kg_n2o, p_desde,
            CASE WHEN f.vigente_hasta >= p_desde THEN f.vigente_hasta END)
    RETURNING id INTO nuevo_id;

    IF f.vigente_hasta IS NULL OR f.vigente_hasta >= p_desde THEN
        UPDATE factor_emision SET vigente_hasta = p_desde - 1 WHERE id = f.id;
    END IF;

    -- Los registros desde esa fecha que usaban la versión anterior deben recalcularse con la nueva.
    UPDATE calculo_emision ce SET vigente = false
    FROM registro_actividad r
    WHERE ce.registro_id = r.id AND ce.factor_id = f.id AND ce.vigente AND r.fecha_inicio >= p_desde;
    GET DIAGNOSTICS anulados = ROW_COUNT;

    RAISE NOTICE 'Factor % creado (versión de % desde %). Cálculos anulados: %. Vuelve a calcular los períodos abiertos.',
        nuevo_id, p_factor_id, p_desde, anulados;
    RETURN nuevo_id;
END;
$$;

CREATE OR REPLACE FUNCTION corregir_factor_comun(
    p_factor_id BIGINT,
    p_kg_co2e   NUMERIC,
    p_kg_co2    NUMERIC DEFAULT 0,
    p_kg_ch4    NUMERIC DEFAULT 0,
    p_kg_n2o    NUMERIC DEFAULT 0)
RETURNS INT
LANGUAGE plpgsql AS $$
DECLARE
    f         factor_emision%ROWTYPE;
    anulados  INT;
BEGIN
    SELECT * INTO f FROM factor_emision WHERE id = p_factor_id FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'El factor % no existe.', p_factor_id;
    END IF;
    IF f.organizacion_id IS NOT NULL THEN
        RAISE EXCEPTION 'El factor % es propio de una organización: se edita desde la app.', p_factor_id;
    END IF;
    IF p_kg_co2e IS NULL OR p_kg_co2e <= 0 THEN
        RAISE EXCEPTION 'kg_co2e debe ser mayor que cero.';
    END IF;

    -- Cualquier cálculo (vigente o no) de un período cerrado: su cifra debe seguir siendo verificable.
    IF EXISTS (
        SELECT 1 FROM calculo_emision ce
        JOIN registro_actividad r ON r.id = ce.registro_id
        JOIN periodo_reporte p ON p.id = r.periodo_id
        WHERE ce.factor_id = f.id AND p.bloqueado
    ) THEN
        RAISE EXCEPTION 'El factor % se usó en períodos cerrados y no se puede corregir. Usa nueva_version_factor_comun o reabre esos períodos.',
            p_factor_id;
    END IF;

    UPDATE factor_emision
    SET kg_co2e = p_kg_co2e, kg_co2 = p_kg_co2, kg_ch4 = p_kg_ch4, kg_n2o = p_kg_n2o
    WHERE id = f.id;

    UPDATE calculo_emision SET vigente = false WHERE factor_id = f.id AND vigente;
    GET DIAGNOSTICS anulados = ROW_COUNT;

    RAISE NOTICE 'Factor % corregido. Cálculos anulados: %. Vuelve a calcular los períodos abiertos.', p_factor_id, anulados;
    RETURN anulados;
END;
$$;
