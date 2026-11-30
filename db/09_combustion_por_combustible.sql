
INSERT INTO categoria_emision (alcance, codigo, nombre) VALUES
    ('1', 'S1_COMB_MOVIL_GASOLINA', 'Combustión móvil · Gasolina'),
    ('1', 'S1_COMB_MOVIL_GLP',      'Combustión móvil · GLP'),
    ('1', 'S1_COMB_MOVIL_GN',       'Combustión móvil · Gas natural (GNV)')
ON CONFLICT (codigo) DO NOTHING;

UPDATE categoria_emision SET nombre = 'Combustión móvil · Diésel'
WHERE codigo = 'S1_COMB_MOVIL' AND nombre = 'Combustión móvil';

WITH nuevos (fuente, anio_fuente, codigo_categoria, descripcion, region, unidad, kg_co2e, desde, hasta) AS (
    VALUES
    -- DEFRA 2025
    ('DESNZ/DEFRA GHG conversion factors', 2025, 'S1_COMB_MOVIL_GASOLINA', 'Gasolina, mezcla promedio con biocombustible (DEFRA 1_101_1017_8_1)', 'GB', 'l',  2.06916, DATE '2025-01-01', DATE '2025-12-31'),
    ('DESNZ/DEFRA GHG conversion factors', 2025, 'S1_COMB_MOVIL_GASOLINA', 'Gasolina 100 % mineral (DEFRA 1_101_1018_8_1)',                        NULL, 'l',  2.33984, DATE '2025-01-01', DATE '2025-12-31'),
    ('DESNZ/DEFRA GHG conversion factors', 2025, 'S1_COMB_MOVIL_GLP',      'GLP (DEFRA 1_100_1003_8_1)',                                            NULL, 'l',  1.55713, DATE '2025-01-01', DATE '2025-12-31'),
    ('DESNZ/DEFRA GHG conversion factors', 2025, 'S1_COMB_MOVIL_GN',       'Gas natural (DEFRA 1_100_1004_1_1)',                                    NULL, 'm3', 2.06672, DATE '2025-01-01', DATE '2025-12-31'),
    ('DESNZ/DEFRA GHG conversion factors', 2025, 'S1_COMB_MOVIL_GN',       'GNC, litros de gas comprimido (DEFRA 1_100_1001_8_1)',                  NULL, 'l',  0.45070, DATE '2025-01-01', DATE '2025-12-31'),
    -- DEFRA 2026 (vigentes hasta que se publique el set 2027)
    ('DESNZ/DEFRA GHG conversion factors', 2026, 'S1_COMB_MOVIL_GASOLINA', 'Gasolina, mezcla promedio con biocombustible (DEFRA 1_101_1017_8_1)', 'GB', 'l',  2.07500, DATE '2026-01-01', NULL::date),
    ('DESNZ/DEFRA GHG conversion factors', 2026, 'S1_COMB_MOVIL_GASOLINA', 'Gasolina 100 % mineral (DEFRA 1_101_1018_8_1)',                        NULL, 'l',  2.35372, DATE '2026-01-01', NULL::date),
    ('DESNZ/DEFRA GHG conversion factors', 2026, 'S1_COMB_MOVIL_GLP',      'GLP (DEFRA 1_100_1003_8_1)',                                            NULL, 'l',  1.55713, DATE '2026-01-01', NULL::date),
    ('DESNZ/DEFRA GHG conversion factors', 2026, 'S1_COMB_MOVIL_GN',       'Gas natural (DEFRA 1_100_1004_1_1)',                                    NULL, 'm3', 2.02633, DATE '2026-01-01', NULL::date),
    ('DESNZ/DEFRA GHG conversion factors', 2026, 'S1_COMB_MOVIL_GN',       'GNC, litros de gas comprimido (DEFRA 1_100_1001_8_1)',                  NULL, 'l',  0.43885, DATE '2026-01-01', NULL::date),
    -- Perú, valores del usuario (kg CO2e/MMBtu)
    ('Valores entregados por el usuario (Perú, sin verificar con MINAM)', 2025, 'S1_COMB_MOVIL_GASOLINA', 'Gasolina/gasohol Perú, factor energético (valor del usuario)', 'PE', 'mmbtu', 71.52, DATE '2025-01-01', NULL::date),
    ('Valores entregados por el usuario (Perú, sin verificar con MINAM)', 2025, 'S1_COMB_MOVIL_GLP',      'GLP Perú, factor energético (valor del usuario)',              'PE', 'mmbtu', 66.41, DATE '2025-01-01', NULL::date),
    ('Valores entregados por el usuario (Perú, sin verificar con MINAM)', 2025, 'S1_COMB_MOVIL_GN',       'Gas natural Perú, factor energético (valor del usuario)',      'PE', 'mmbtu', 59.05, DATE '2025-01-01', NULL::date)
)
INSERT INTO factor_emision (fuente_id, categoria_id, descripcion, region, unidad_actividad, kg_co2e, vigente_desde, vigente_hasta)
SELECT f.id, c.id, n.descripcion, n.region, n.unidad, n.kg_co2e, n.desde, n.hasta
FROM nuevos n
JOIN fuente_factor f ON f.nombre = n.fuente AND f.anio = n.anio_fuente
JOIN categoria_emision c ON c.codigo = n.codigo_categoria
WHERE NOT EXISTS (
    SELECT 1 FROM factor_emision e
    WHERE e.fuente_id = f.id AND e.categoria_id = c.id AND e.unidad_actividad = n.unidad
      AND e.region IS NOT DISTINCT FROM n.region AND e.vigente_desde = n.desde
);
