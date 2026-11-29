-- Datos de ejemplo para probar el flujo completo.
-- IMPORTANTE: los factores de emisión de este archivo son ILUSTRATIVOS.
-- Antes de reportar emisiones reales, reemplazarlos por una fuente oficial (DEFRA, IPCC, factor de red eléctrica nacional).

INSERT INTO organizacion (nombre, pais, enfoque_limite, anio_base)
VALUES ('Demo SpA', 'CL', 'control_operacional', 2025);

INSERT INTO instalacion (organizacion_id, nombre, tipo, pais, region)
VALUES (1, 'Planta Norte', 'planta', 'CL', 'CL');

INSERT INTO usuario (organizacion_id, email, hash_clave, rol)
VALUES (1, 'demo@local', 'sin-uso', 'admin');

INSERT INTO periodo_reporte (organizacion_id, anio) VALUES (1, 2025);

INSERT INTO categoria_emision (alcance, codigo, nombre) VALUES
    ('1', 'S1_COMB_MOVIL', 'Combustión móvil'),
    ('2', 'S2_ELEC',       'Electricidad adquirida'),
    ('3', 'S3_C1',         'Bienes y servicios comprados');

INSERT INTO fuente_factor (nombre, anio, version)
VALUES ('Ejemplo (valores ilustrativos)', 2025, 'v1');

INSERT INTO factor_emision
    (fuente_id, categoria_id, descripcion, region, unidad_actividad, kg_co2e, vigente_desde)
VALUES
    (1, 1, 'Diésel (ejemplo)',               'CL', 'l',   2.68, '2025-01-01'),
    (1, 2, 'Electricidad de red (ejemplo)',  'CL', 'kwh', 0.35, '2025-01-01'),
    (1, 3, 'Gasto promedio (ejemplo)',       NULL, 'usd', 0.35, '2025-01-01');

INSERT INTO registro_actividad
    (instalacion_id, periodo_id, categoria_id, fecha_inicio, fecha_fin, cantidad, unidad, referencia_doc, creado_por)
VALUES
    (1, 1, 1, '2025-01-01', '2025-01-31', 1000, 'l',   'FAC-001', 1),
    (1, 1, 2, '2025-01-01', '2025-01-31', 5000, 'kWh', 'FAC-002', 1),
    (1, 1, 3, '2025-01-01', '2025-01-31', 2000, 'usd', 'FAC-003', 1),
    (1, 1, 1, '2025-02-01', '2025-02-28',  100, 'gal', 'FAC-004', 1);
