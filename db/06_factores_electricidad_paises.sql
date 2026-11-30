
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
