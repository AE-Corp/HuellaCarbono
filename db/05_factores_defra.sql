-- Factores de emisión oficiales del Reino Unido (DESNZ, antes DEFRA): "Greenhouse gas reporting: conversion factors".
-- Es idempotente: se puede ejecutar más de una vez.
-- En una base nueva se aplica sola (docker compose). En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/05_factores_defra.sql
--
-- Fuentes (archivo "flat format", hoja "Factors by Category"; entre paréntesis, el ID de la fila):
--   2025: https://assets.publishing.service.gov.uk/media/6846b6ea57f3515d9611f0dd/ghg-conversion-factors-2025-flat-format.xlsx
--   2026: https://assets.publishing.service.gov.uk/media/6a6c9748862aaf18d9c62ac9/ghg-conversion-factors-2026-flat-format-revised.xlsx
--
-- Qué cubre DEFRA y qué no:
--   - Diésel por litro (Alcance 1): es química del combustible, vale para cualquier país.
--       * Reino Unido (GB): "Diesel (average biofuel blend)", la mezcla de surtidor británica (≈7 % biodiésel).
--       * Resto del mundo (región NULL, genérico): "Diesel (100% mineral diesel)", sin suponer un contenido
--         de biocombustible que en cada país es distinto.
--   - Electricidad (Alcance 2): DEFRA solo publica la red del Reino Unido ("Electricity: UK"). NO tiene factores
--     para Chile, Argentina ni Estados Unidos: esos deben venir de la fuente oficial de cada país.
--   - Gasto en USD (Alcance 3): DEFRA no publica factores por gasto en estos archivos.
--
-- Se guarda solo el total kg CO2e. Las columnas kg_co2/kg_ch4/kg_n2o quedan en 0 a propósito: DEFRA entrega
-- cada gas ya expresado en kg CO2e, y si se cargaran el motor les volvería a aplicar el GWP.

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
