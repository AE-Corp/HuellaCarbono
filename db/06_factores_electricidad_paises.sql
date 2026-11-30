-- Factores oficiales de electricidad de red (Alcance 2, método basado en ubicación) para Chile, Argentina
-- y Estados Unidos. DEFRA solo publica la red del Reino Unido (ver 05_factores_defra.sql), así que cada país
-- usa la fuente oficial de su gobierno. Es idempotente: se puede ejecutar más de una vez.
-- En una base nueva se aplica sola (docker compose). En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/06_factores_electricidad_paises.sql
--
-- CHILE (CL) — Sistema Eléctrico Nacional (SEN), Ministerio de Energía (AR5), publicado por HuellaChile (MMA):
--   https://huellachile.mma.gob.cl/wp-content/uploads/2026/05/HuellaChile-Factores-de-emision2025_-Org-y-Ev_v2-Version-resumen.xlsx
--   Hoja RESUMEN, "2.1 Electricidad / Sistema Eléctrico Nacional", kgCO2e/kWh:
--     2025 → 0,2467249809219505 (fila 189)    2024 → 0,21313980791418277 (fila 186)
--   No hay aún promedio anual oficial de 2026 (desde enero de 2026 Energía Abierta publica valores mensuales con la
--   metodología de la Res. Ex. 61/2026, que puede no ser comparable). Para 2026 se usa el de 2025 hasta que se publique.
--
-- ARGENTINA (AR) — Subsecretaría de Ambiente, SNIGEI-AR, "Factores de Emisión GEI ... para Huella de Carbono 2025":
--   https://inventariogei.ambiente.gob.ar/files/Factores_de_Emision_SNIGEIAR_para_HC_2025.pdf
--   Tabla 5 "Uso de electricidad", año 2022 (el más reciente; se actualiza con el próximo Informe Nacional de Inventario):
--     0,283 kg CO2/kWh · 0,0000167 kg CH4/kWh · 0,0000097 kg N2O/kWh
--   Se cargan los tres gases y el motor los suma con GWP AR5 (CH4 28, N2O 265), igual que el documento:
--     0,283 + 0,0000167 × 28 + 0,0000097 × 265 = 0,2860381 kg CO2e/kWh.
--
-- ESTADOS UNIDOS (US) — EPA eGRID2023 (datos 2023), Revision 2 del 12/06/2025, promedio nacional:
--   https://www.epa.gov/system/files/documents/2025-06/summary_tables_rev2.xlsx (Table 1, fila "U.S.")
--   Total output emission rate CO2e = 770,884 lb/MWh → × 0,45359237 / 1000 = 0,34966710 kg CO2e/kWh.
--   Es la edición más reciente de eGRID; se usa para 2025 y 2026 hasta que la EPA publique la siguiente.
--   Solo se guarda el total (los gases por separado en lb/MWh vienen redondeados y no reproducen el total publicado).

INSERT INTO fuente_factor (nombre, anio, version, url) VALUES
    ('Ministerio de Energía de Chile (HuellaChile, MMA)', 2025, 'Base de factores 2025 v2',
     'https://huellachile.mma.gob.cl/recursos-material-de-apoyo/'),
    ('Subsecretaría de Ambiente de Argentina (SNIGEI-AR)', 2025, 'Factores para Huella de Carbono 2025 (INGEI 2022)',
     'https://inventariogei.ambiente.gob.ar/files/Factores_de_Emision_SNIGEIAR_para_HC_2025.pdf'),
    ('EPA eGRID', 2023, 'eGRID2023 Revision 2 (12/06/2025)',
     'https://www.epa.gov/egrid/summary-data')
ON CONFLICT (nombre, anio, version) DO NOTHING;

WITH nuevos (fuente, anio_fuente, descripcion, region, kg_co2e, kg_co2, kg_ch4, kg_n2o, desde, hasta) AS (
    VALUES
    ('Ministerio de Energía de Chile (HuellaChile, MMA)', 2025,
     'Electricidad SEN Chile 2025', 'CL', 0.24672498, 0::numeric, 0::numeric, 0::numeric, DATE '2025-01-01', DATE '2025-12-31'),
    ('Ministerio de Energía de Chile (HuellaChile, MMA)', 2025,
     'Electricidad SEN Chile 2025 (último publicado, se usa en 2026)', 'CL', 0.24672498, 0, 0, 0, DATE '2026-01-01', NULL::date),
    ('Subsecretaría de Ambiente de Argentina (SNIGEI-AR)', 2025,
     'Electricidad red Argentina 2022 (último publicado)', 'AR', 0.2860381, 0.283, 0.0000167, 0.0000097, DATE '2025-01-01', NULL::date),
    ('EPA eGRID', 2023,
     'Electricidad red EE. UU., promedio nacional eGRID2023', 'US', 0.34966710, 0, 0, 0, DATE '2025-01-01', NULL::date)
)
INSERT INTO factor_emision (fuente_id, categoria_id, descripcion, region, unidad_actividad,
                            kg_co2e, kg_co2, kg_ch4, kg_n2o, vigente_desde, vigente_hasta)
SELECT f.id, c.id, n.descripcion, n.region, 'kwh', n.kg_co2e, n.kg_co2, n.kg_ch4, n.kg_n2o, n.desde, n.hasta
FROM nuevos n
JOIN fuente_factor f ON f.nombre = n.fuente AND f.anio = n.anio_fuente
JOIN categoria_emision c ON c.codigo = 'S2_ELEC'
WHERE NOT EXISTS (
    SELECT 1 FROM factor_emision e
    WHERE e.fuente_id = f.id AND e.categoria_id = c.id AND e.region = n.region AND e.vigente_desde = n.desde
);

-- La electricidad de ejemplo del seed (0,35, región CL, "valores ilustrativos") queda sin vigencia: ahora hay
-- factor oficial para Chile. No se borra porque los cálculos anteriores lo referencian.
UPDATE factor_emision e
SET vigente_hasta = e.vigente_desde - 1
FROM fuente_factor f, categoria_emision c
WHERE e.fuente_id = f.id AND f.nombre = 'Ejemplo (valores ilustrativos)'
  AND e.categoria_id = c.id AND c.codigo = 'S2_ELEC'
  AND (e.vigente_hasta IS NULL OR e.vigente_hasta >= e.vigente_desde);
