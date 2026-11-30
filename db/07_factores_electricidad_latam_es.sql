-- Factores oficiales de electricidad de red (Alcance 2) para Colombia, España, México y Uruguay.
-- Es idempotente: se puede ejecutar más de una vez.
-- En una base nueva se aplica sola (docker compose). En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/07_factores_electricidad_latam_es.sql
--
-- Cuando un país aún no publica el año en curso, se usa el último publicado (con vigencia abierta) hasta que
-- salga el siguiente; al cargarlo, cerrar la vigencia del anterior.
--
-- COLOMBIA (CO) — UPME, Resolución 000085 de 2026 (23/02/2026, Diario Oficial 53.409), art. 1, letra B
--   "Factor de emisión para inventarios de GEI": 0.220 tonCO2eq/MWh, año 2024 (no hay resolución para 2025).
--   https://gestornormativo.creg.gov.co/gestor/entorno/docs/resolucion_upme_0085_2026.htm
--
-- ESPAÑA (ES) — MITECO, Registro de huella de carbono, "Factores de emisión" (hoja 5, Factores de mix eléctricos),
--   "Mix sin GdO" (comercializadora desconocida o sin garantías de origen): 2025 → 0.258 kg CO2e/kWh (2024: 0.283).
--   https://www.miteco.gob.es/content/dam/miteco/es/cambio-climatico/temas/mitigacion-politicas-y-medidas/factoresemision_tcm30-542746.xlsx
--   Nota: con contrato de garantía de origen renovable el factor es 0 y depende de la comercializadora; este es el
--   valor por defecto del Registro.
--
-- MÉXICO (MX) — SEMARNAT / Registro Nacional de Emisiones:
--   Aviso 28/02/2025: factor del Sistema Eléctrico Nacional 2024 = 0.444 tCO2e/MWh (notificado por la CRE).
--   Aviso 29/05/2026: el factor 2025 sigue en estimación (SENER); mientras tanto se debe usar el de 2024.
--   https://www.gob.mx/cms/uploads/attachment/file/981194/aviso_fesen_2024.pdf
--   https://www.gob.mx/cms/uploads/attachment/file/1081506/aviso_factor_de_emision_electrico_coa_2026.pdf
--
-- URUGUAY (UY) — MIEM/DNE, Balance Energético Nacional, dataset "BEN - Factor de emisión de CO2 del SIN"
--   (catálogo de datos abiertos, actualizado 10/08/2026), columna FE_SIN en t CO2/GWh:
--   2025 → 12.124 (= 0.012124 kg CO2/kWh)   2024 → 6.263. Es solo CO2 (el MIEM no publica CH4/N2O de la red).
--   https://catalogodatos.gub.uy/dataset/miem-ben-factor-de-emision-de-co2-del-sin
--
-- PERÚ (PE) — NO incluido: el factor oficial del MINAM (Huella de Carbono Perú) no se pudo obtener de la fuente
--   oficial (el portal rechaza el acceso automatizado). Cargarlo cuando se tenga el documento del MINAM.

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
