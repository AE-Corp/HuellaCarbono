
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
