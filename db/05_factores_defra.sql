
INSERT INTO fuente_factor (nombre, anio, version, url) VALUES
    ('DESNZ/DEFRA GHG conversion factors', 2025, 'flat format (10/06/2025)',
     'https://www.gov.uk/government/publications/greenhouse-gas-reporting-conversion-factors-2025'),
    ('DESNZ/DEFRA GHG conversion factors', 2026, 'flat format revisado (31/07/2026)',
     'https://www.gov.uk/government/publications/greenhouse-gas-reporting-conversion-factors-2026')
ON CONFLICT (nombre, anio, version) DO NOTHING;

WITH nuevos (anio, codigo_categoria, descripcion, region, unidad, kg_co2e, desde, hasta) AS (
    VALUES
    -- 2025 (válidos para actividad de 2025)
    (2025, 'S1_COMB_MOVIL', 'Diésel, mezcla promedio con biocombustible (DEFRA 1_101_1011_8_1)', 'GB', 'l',   2.57082, DATE '2025-01-01', DATE '2025-12-31'),
    (2025, 'S1_COMB_MOVIL', 'Diésel 100 % mineral (DEFRA 1_101_1012_8_1)',                        NULL, 'l',   2.66155, DATE '2025-01-01', DATE '2025-12-31'),
    (2025, 'S2_ELEC',       'Electricidad de red, Reino Unido (DEFRA 7_400_4000_5_1)',           'GB', 'kwh', 0.17700, DATE '2025-01-01', DATE '2025-12-31'),
    -- 2026 (vigentes desde 2026, sin fecha de término hasta que se publique el set 2027)
    (2026, 'S1_COMB_MOVIL', 'Diésel, mezcla promedio con biocombustible (DEFRA 1_101_1011_8_1)', 'GB', 'l',   2.58354, DATE '2026-01-01', NULL::date),
    (2026, 'S1_COMB_MOVIL', 'Diésel 100 % mineral (DEFRA 1_101_1012_8_1)',                        NULL, 'l',   2.66155, DATE '2026-01-01', NULL::date),
    (2026, 'S2_ELEC',       'Electricidad de red, Reino Unido (DEFRA 7_400_4000_5_1)',           'GB', 'kwh', 0.13096, DATE '2026-01-01', NULL::date)
)
INSERT INTO factor_emision (fuente_id, categoria_id, descripcion, region, unidad_actividad, kg_co2e, vigente_desde, vigente_hasta)
SELECT f.id, c.id, n.descripcion, n.region, n.unidad, n.kg_co2e, n.desde, n.hasta
FROM nuevos n
JOIN fuente_factor f ON f.nombre = 'DESNZ/DEFRA GHG conversion factors' AND f.anio = n.anio
JOIN categoria_emision c ON c.codigo = n.codigo_categoria
WHERE NOT EXISTS (
    SELECT 1 FROM factor_emision e
    WHERE e.fuente_id = f.id AND e.categoria_id = c.id AND e.unidad_actividad = n.unidad
      AND e.region IS NOT DISTINCT FROM n.region AND e.vigente_desde = n.desde
);

-- El diésel de ejemplo del seed (2,68, región CL, "valores ilustrativos") queda sin vigencia: al ser regional,
-- el cálculo lo preferiría sobre el genérico de DEFRA. No se borra porque los cálculos anteriores lo referencian.
-- La electricidad y el gasto de ejemplo se mantienen hasta cargar factores oficiales de cada país.
UPDATE factor_emision e
SET vigente_hasta = e.vigente_desde - 1
FROM fuente_factor f, categoria_emision c
WHERE e.fuente_id = f.id AND f.nombre = 'Ejemplo (valores ilustrativos)'
  AND e.categoria_id = c.id AND c.codigo = 'S1_COMB_MOVIL'
  AND (e.vigente_hasta IS NULL OR e.vigente_hasta >= e.vigente_desde);
