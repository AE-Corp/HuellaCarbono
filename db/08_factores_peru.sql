-- Factores para Perú (PE). Es idempotente: se puede ejecutar más de una vez.
-- En una base nueva se aplica sola (docker compose). En una base existente:
--   docker exec -i pg-huella psql -U postgres -d huella < db/08_factores_peru.sql
--
-- ORIGEN: valores entregados por el usuario el 30/11/2026. No se contrastaron con el documento oficial del MINAM
-- (el portal Huella de Carbono Perú no permitió el acceso automatizado). Reemplazar por la cifra oficial cuando
-- se tenga el documento: cerrar la vigencia de estas filas e insertar las nuevas.
--
--   Electricidad (red / SEIN): ~0,238 kg CO2e/kWh  → se carga 0,238.
--   Diésel (B5): 77,63 t CO2e / 10^9 BTU (factor energético base)
--     → 77,63 t / 10^9 BTU = 77 630 kg / 1 000 MMBtu = 77,63 kg CO2e/MMBtu. Se carga en MMBtu (millones de BTU):
--       pasarlo a litros exige el poder calorífico del diésel B5, que no se entregó.
--   Gasolina/gasohol (71,52), GLP (66,41) y gas natural (59,05) t CO2e/10^9 BTU: NO se cargan. La categoría
--     "Combustión móvil" no distingue el tipo de combustible y varios factores en la misma unidad (MMBtu) harían
--     que el cálculo eligiera uno de ellos sin criterio. Requiere separar categorías por combustible.

INSERT INTO fuente_factor (nombre, anio, version) VALUES
    ('Valores entregados por el usuario (Perú, sin verificar con MINAM)', 2025, '30/11/2026')
ON CONFLICT (nombre, anio, version) DO NOTHING;

WITH nuevos (codigo_categoria, descripcion, unidad, kg_co2e) AS (
    VALUES
    ('S2_ELEC',       'Electricidad red SEIN Perú (valor del usuario, ~0,238)',      'kwh',   0.238),
    ('S1_COMB_MOVIL', 'Diésel B5 Perú, factor energético (valor del usuario)',       'mmbtu', 77.63)
)
INSERT INTO factor_emision (fuente_id, categoria_id, descripcion, region, unidad_actividad, kg_co2e, vigente_desde, vigente_hasta)
SELECT f.id, c.id, n.descripcion, 'PE', n.unidad, n.kg_co2e, DATE '2025-01-01', NULL
FROM nuevos n
JOIN fuente_factor f ON f.nombre = 'Valores entregados por el usuario (Perú, sin verificar con MINAM)' AND f.anio = 2025
JOIN categoria_emision c ON c.codigo = n.codigo_categoria
WHERE NOT EXISTS (
    SELECT 1 FROM factor_emision e
    WHERE e.fuente_id = f.id AND e.categoria_id = c.id AND e.region = 'PE' AND e.unidad_actividad = n.unidad
);
