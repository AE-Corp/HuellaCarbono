
INSERT INTO fuente_factor (nombre, anio, version, url) VALUES
    ('UPME Colombia', 2024, 'Resolución 000085 de 2026',
     'https://gestornormativo.creg.gov.co/gestor/entorno/docs/resolucion_upme_0085_2026.htm'),
    ('MITECO España (Registro de huella de carbono)', 2025, 'Factores de emisión, mix sin GdO 2025',
     'https://www.miteco.gob.es/es/cambio-climatico/temas/registro-huella/huella-de-carbonoinscripcion.html'),
    ('SEMARNAT México (RENE)', 2024, 'Aviso FESEN 2024 (28/02/2025) y aviso COA 2026 (29/05/2026)',
     'https://www.gob.mx/semarnat/acciones-y-programas/registro-nacional-de-emisiones-rene'),
    ('MIEM Uruguay (Balance Energético Nacional)', 2025, 'Factor de emisión de CO2 del SIN (dataset 10/08/2026)',
     'https://catalogodatos.gub.uy/dataset/miem-ben-factor-de-emision-de-co2-del-sin')
ON CONFLICT (nombre, anio, version) DO NOTHING;

WITH nuevos (fuente, anio_fuente, descripcion, region, kg_co2e, desde, hasta) AS (
    VALUES
    ('UPME Colombia', 2024,
     'Electricidad SIN Colombia 2024, inventarios GEI (último publicado)', 'CO', 0.220, DATE '2025-01-01', NULL::date),
    ('MITECO España (Registro de huella de carbono)', 2025,
     'Electricidad España, mix sin GdO 2025', 'ES', 0.258, DATE '2025-01-01', DATE '2025-12-31'),
    ('MITECO España (Registro de huella de carbono)', 2025,
     'Electricidad España, mix sin GdO 2025 (último publicado, se usa en 2026)', 'ES', 0.258, DATE '2026-01-01', NULL::date),
    ('SEMARNAT México (RENE)', 2024,
     'Electricidad Sistema Eléctrico Nacional México 2024 (vigente según aviso SEMARNAT)', 'MX', 0.444, DATE '2025-01-01', NULL::date),
    ('MIEM Uruguay (Balance Energético Nacional)', 2025,
     'Electricidad SIN Uruguay 2025 (solo CO2)', 'UY', 0.012124, DATE '2025-01-01', DATE '2025-12-31'),
    ('MIEM Uruguay (Balance Energético Nacional)', 2025,
     'Electricidad SIN Uruguay 2025 (último publicado, se usa en 2026; solo CO2)', 'UY', 0.012124, DATE '2026-01-01', NULL::date)
)
INSERT INTO factor_emision (fuente_id, categoria_id, descripcion, region, unidad_actividad, kg_co2e, vigente_desde, vigente_hasta)
SELECT f.id, c.id, n.descripcion, n.region, 'kwh', n.kg_co2e, n.desde, n.hasta
FROM nuevos n
JOIN fuente_factor f ON f.nombre = n.fuente AND f.anio = n.anio_fuente
JOIN categoria_emision c ON c.codigo = 'S2_ELEC'
WHERE NOT EXISTS (
    SELECT 1 FROM factor_emision e
    WHERE e.fuente_id = f.id AND e.categoria_id = c.id AND e.region = n.region AND e.vigente_desde = n.desde
);
