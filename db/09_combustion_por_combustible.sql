-- Combustión móvil separada por tipo de combustible: una categoría por combustible, para que cada factor
-- quede ligado a su combustible y el cálculo nunca confunda, por ejemplo, gasolina con diésel.
-- Es idempotente: se puede ejecutar más de una vez.
-- En una base nueva se aplica sola (docker compose). En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/09_combustion_por_combustible.sql
--
-- La categoría existente S1_COMB_MOVIL se mantiene (mismo id y código: sus registros y factores son de diésel)
-- y solo cambia su nombre a "Combustión móvil · Diésel".
--
-- Factores DEFRA (DESNZ), mismos archivos que 05_factores_defra.sql (flat format 2025 y 2026, hoja
-- "Factors by Category"; entre paréntesis, el ID de la fila). Igual que con el diésel:
--   * Reino Unido (GB): mezcla promedio con biocombustible; resto del mundo (genérico): 100 % mineral.
--   * Se guarda solo el total kg CO2e.
--   Gasolina, mezcla promedio (1_101_1017_8_1), l:  2025 → 2,06916   2026 → 2,07500
--   Gasolina 100 % mineral    (1_101_1018_8_1), l:  2025 → 2,33984   2026 → 2,35372
--   GLP                       (1_100_1003_8_1), l:  2025 → 1,55713   2026 → 1,55713
--   Gas natural               (1_100_1004_1_1), m³: 2025 → 2,06672   2026 → 2,02633
--   GNC (gas comprimido)      (1_100_1001_8_1), l:  2025 → 0,45070   2026 → 0,43885
--     Litros de gas COMPRIMIDO. Sin este factor, un registro en litros se convertiría a m³ a presión normal
--     (1 l = 0,001 m³) y daría unas 200 veces menos emisiones. El motor prefiere el factor en la misma unidad.
--
-- Perú: valores entregados por el usuario (30/11/2026, sin verificar con el MINAM), en t CO2e / 10^9 BTU,
-- que equivalen a kg CO2e/MMBtu: gasolina/gasohol 71,52 · GLP 66,41 · gas natural 59,05.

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
