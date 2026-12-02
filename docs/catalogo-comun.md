# Mantener el catálogo común de factores

El catálogo común (factores con `organizacion_id` NULL) lo comparten todas las organizaciones, por eso la app
no deja editarlo. Se mantiene con SQL usando las funciones de `db/11_mantenimiento_catalogo.sql`.

> ¿El cambio es solo para una organización? Entonces no toques el catálogo: crea un **factor propio** en la app
> (Factores de emisión → Nuevo factor). Al calcular tiene prioridad sobre el común.

## 0. Una sola vez: instalar las funciones

En una base nueva se instalan solas. En una base existente:

```bash
docker exec -i pg-huella psql -U postgres -d huella < db/11_mantenimiento_catalogo.sql
```

## 1. Encontrar el factor

```sql
SELECT f.id, c.nombre AS categoria, f.descripcion, f.region, f.unidad_actividad AS unidad,
       f.kg_co2e, (f.kg_co2 + f.kg_ch4 + f.kg_n2o) > 0 AS con_desglose,
       f.vigente_desde, f.vigente_hasta, ff.nombre AS fuente, ff.anio
FROM factor_emision f
JOIN categoria_emision c ON c.id = f.categoria_id
JOIN fuente_factor ff ON ff.id = f.fuente_id
WHERE f.organizacion_id IS NULL
  AND f.region = 'CL'                 -- ajusta el filtro
ORDER BY c.id, f.region, f.vigente_desde DESC;
```

## 2. Elegir el caso

| Situación | Función | Qué hace |
|---|---|---|
| El valor **cambió desde una fecha** (factor de red del año nuevo, nueva edición DEFRA) | `nueva_version_factor_comun` | Cierra la vigencia del factor actual el día antes y agrega uno nuevo. Lo anterior a esa fecha no cambia. |
| El valor **estaba mal** desde el principio | `corregir_factor_comun` | Reemplaza el valor en el mismo factor. |

Ninguna de las dos deja tocar cifras de **períodos cerrados**: si afectarían a uno, fallan con un mensaje que
dice qué hacer. Las dos anulan los cálculos afectados de los períodos abiertos; después hay que **volver a
calcular** esos períodos (botón «Calcular período» en Inventario).

### Nueva versión desde una fecha

```sql
-- Factor 42 vale 0,2814 kg CO2e/kWh desde el 1 de enero de 2027, misma fuente y descripción.
SELECT nueva_version_factor_comun(42, 0.2814, DATE '2027-01-01');
```

Con fuente nueva (primero se crea la fuente):

```sql
BEGIN;
INSERT INTO fuente_factor (nombre, anio, version, url)
VALUES ('Coordinador Eléctrico Nacional', 2027, 'v1', 'https://…')
ON CONFLICT (nombre, anio, version) DO NOTHING;

SELECT nueva_version_factor_comun(
    p_factor_id   => 42,
    p_kg_co2e     => 0.2814,
    p_desde       => DATE '2027-01-01',
    p_fuente_id   => (SELECT id FROM fuente_factor WHERE nombre = 'Coordinador Eléctrico Nacional' AND anio = 2027 AND version = 'v1'),
    p_descripcion => 'Electricidad red SEN 2027');
COMMIT;
```

### Corregir un valor erróneo

```sql
SELECT corregir_factor_comun(42, 0.2950);   -- devuelve cuántos cálculos quedaron por recalcular
```

## Desglose por gas (importante)

Si un factor tiene `kg_co2`, `kg_ch4` o `kg_n2o` distintos de cero (columna `con_desglose` de la consulta),
**el motor calcula con esos valores e ignora `kg_co2e`**. Por eso las dos funciones dejan el desglose en cero
salvo que lo indiques, y así manda el `kg_co2e` nuevo. Si tienes el desglose de la fuente oficial, pásalo
(debe ser coherente con `kg_co2e`):

```sql
SELECT nueva_version_factor_comun(42, 0.2814, DATE '2027-01-01',
    p_kg_co2 => 0.2790, p_kg_ch4 => 0.00002, p_kg_n2o => 0.000008);
```

## Guardarlo como script

Para que quede registro del cambio y se pueda aplicar en otras bases, guárdalo como el siguiente script
numerado de `db/` (p. ej. `db/12_factores_2027.sql`), envuelto en `BEGIN; … COMMIT;`. Ojo: los scripts de `db/`
corren solos en una base nueva, así que el script debe funcionar también allí (busca el factor por categoría,
región y fecha en vez de usar un `id` fijo, porque los `id` pueden cambiar entre bases):

```sql
BEGIN;
SELECT nueva_version_factor_comun(f.id, 0.2814, DATE '2027-01-01')
FROM factor_emision f JOIN categoria_emision c ON c.id = f.categoria_id
WHERE f.organizacion_id IS NULL AND c.codigo = '<codigo_categoria>' AND f.region = 'CL'
  AND lower(f.unidad_actividad) = 'kwh' AND f.vigente_hasta IS NULL;
COMMIT;
```

Los cambios hechos con estas funciones no aparecen en el Historial de la app (el historial registra acciones
de usuarios de una organización); el registro es el propio script en el repositorio.
