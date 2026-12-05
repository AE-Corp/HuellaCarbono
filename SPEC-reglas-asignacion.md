# Spec: reglas-asignacion

Módulo 3 de `MAPA-facturas-automaticas.md`. Estado: **implementado** (aprobada el 03/12/2026, con las tres
propuestas de «Open Questions»).

**Ajustes al implementar:**
- Con varios registros de una misma factura, cada `Documento` lleva su primera línea (`33-1001 76444444-2 L2`),
  porque la app no permite repetir el N.º de documento en una organización.
- Historial con dos entidades, `regla_proveedor` y `regla_instalacion` (en vez de `regla` + tipo), porque los ids
  vienen de tablas distintas y se mezclarían al filtrar por N.º.
- Los textos de las reglas de instalación por ítem o dirección piden al menos 3 caracteres, para que no coincidan
  con cualquier factura.

## Objetivo
Que el administrador le enseñe a la app, una sola vez por proveedor, cómo convertir sus facturas en registros
de actividad: **qué categoría** es (electricidad, diésel…), **qué ítem** de la factura trae el consumo y
**a qué instalación** corresponde. Con esas reglas, una factura leída por `lector-dte` se traduce en
«registros propuestos» sin intervención humana; si falta una regla, el resultado dice exactamente cuál.

Este módulo **no** crea registros (`procesamiento-automatico`) ni recibe facturas (`recepcion-facturas`). Entrega:
reglas guardadas, un motor puro que las aplica y una prueba en pantalla («Probar con una factura»).

**Usuarios:** el administrador (define y prueba reglas) y `procesamiento-automatico` (aplica el motor).

### Historias
1. Como admin, digo que el RUT `76111111-6` (Distribuidora Eléctrica) es **Electricidad adquirida** y que el
   consumo está en el ítem que dice «energía activa»; el «Cargo fijo mensual» se ignora.
2. Como admin, digo que la estación de servicio `76444444-2` vende **Gasolina** en ítems que dicen «gasolina» y
   **Diésel** en los que dicen «diésel»: una misma factura puede dar dos registros.
3. Como admin, digo que el N.º de cliente `CLI-0045871` (el `CdgIntRecep` de la factura) es **Planta Norte** y
   `CLI-0045872` es **test instalacion**; si un proveedor siempre factura a una sola instalación, se la asigno
   directamente en su regla.
4. Como admin, subo un XML (por ejemplo, uno de `erp_demo`) en «Probar con una factura» y veo qué registros se
   crearían o, si no, qué regla falta, con un botón que abre la regla ya rellenada con el RUT y el N.º de cliente.

## Diseño

### Reglas
**Regla de proveedor** (qué se registra de las facturas de un emisor):

| Campo | Ejemplo | Notas |
|---|---|---|
| RUT emisor | `76111111-6` | obligatorio, validado (dígito verificador) |
| Nombre | «Distribuidora Eléctrica» | informativo; se rellena con la razón social del DTE al probar |
| Ítem contiene | «energía activa» | opcional. Vacío = cualquier ítem. Sin tildes ni mayúsculas |
| Categoría | Electricidad adquirida | obligatoria |
| Unidad si el ítem no trae una reconocible | `kwh` | opcional; solo se usa si `Unidad` del ítem es nula |
| Instalación por defecto | Planta Norte | opcional; se usa si ninguna regla de instalación coincide |

Un RUT puede tener varias reglas (una por tipo de ítem). Para cada ítem de la factura se usa la regla de su
emisor cuyo «ítem contiene» coincide, prefiriendo la más específica (con texto sobre la vacía; a igual
especificidad, el texto más largo). Los ítems sin regla se **ignoran** (cargos fijos, arriendo de medidor).
Repetir RUT + «ítem contiene» → 409.

**Regla de instalación** (a qué instalación va una factura):

| Campo | Ejemplo | Notas |
|---|---|---|
| Se reconoce por | N.º de cliente / Texto en la dirección / Texto en el ítem | `CdgIntRecep`, `DirRecep`, `NmbItem`+`DscItem` |
| Valor | `CLI-0045871` / «Ñipas» / «Medidor 99887766» | N.º de cliente: igualdad exacta (sin espacios ni mayúsculas). Textos: «contiene», sin tildes |
| RUT emisor | `76111111-6` o vacío | vacío = vale para cualquier proveedor |
| Instalación | Planta Norte | de la organización |

Orden para elegir la instalación de un ítem: N.º de cliente → texto en el ítem → texto en la dirección (en
cada nivel, la regla del mismo RUT antes que la genérica) → instalación por defecto de la regla de proveedor →
**si la organización tiene una sola instalación, esa**. Dos reglas del mismo nivel que apuntan a instalaciones
distintas → «por asignar» con el conflicto (no se adivina).

### Motor (puro, sin base de datos)
```csharp
namespace HuellaCarbono.Api.Facturas;

public static class MotorAsignacion
{
    public static ResultadoAsignacion Asignar(DocumentoDte documento, ContextoAsignacion contexto);
}

public sealed record ContextoAsignacion(
    IReadOnlyList<ReglaProveedor> ReglasProveedor,
    IReadOnlyList<ReglaInstalacion> ReglasInstalacion,
    IReadOnlyList<InstalacionAsignable> Instalaciones,   // id, nombre, región
    IReadOnlyList<Factor> Factores);                      // para comprobar que la unidad sirve en esa categoría

public sealed record ResultadoAsignacion(
    IReadOnlyList<RegistroPropuesto> Registros,           // vacío si hay algún motivo bloqueante
    IReadOnlyList<MotivoPendiente> Pendientes,            // qué falta y para qué ítem
    IReadOnlyList<ItemIgnorado> Ignorados);               // ítems sin regla, con su línea y nombre

public sealed record RegistroPropuesto(int CategoriaId, long InstalacionId, decimal Cantidad, string Unidad,
    DateOnly FechaInicio, DateOnly FechaFin, IReadOnlyList<int> Lineas, string Documento);
```
- **Fechas:** `PeriodoDesde`/`PeriodoHasta` si vienen; si no, la fecha de emisión en ambas (combustible).
- **Agrupación:** ítems con igual categoría, instalación y unidad se suman en **un** registro (dos líneas de
  diésel = un registro). Categorías distintas = registros distintos (resuelve la pregunta abierta del mapa).
- **Documento:** `«TipoDTE»-«Folio» «RUT emisor»`, p. ej. `33-1001 76111111-6`, para la detección de duplicados
  que ya existe en los registros.
- **Motivos pendientes** (códigos estables): `sin_regla_proveedor` (ningún ítem tiene regla para ese RUT),
  `sin_instalacion`, `instalacion_ambigua`, `sin_cantidad` (ítem sin `QtyItem`), `unidad_desconocida` (sin unidad
  reconocible ni unidad de la regla), `unidad_no_aplicable` (no hay factor para esa unidad, categoría, fecha y
  región: mismo `MotorCalculo.UnidadesAplicables` que el formulario), `cantidad_no_positiva`.
- **Todo o nada por factura:** si un ítem con regla tiene un motivo pendiente, no se propone ningún registro de
  esa factura (no se registra media factura).
- **Notas de crédito/débito:** el motor las traduce igual que una factura (con su propia cantidad); qué hacer con
  ellas lo decide `procesamiento-automatico`.

### Datos (migración `db/14_reglas_asignacion.sql`, idempotente)
```sql
CREATE TABLE IF NOT EXISTS regla_proveedor (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    rut_emisor      TEXT NOT NULL,                 -- normalizado 12345678-K
    nombre          TEXT,
    item_contiene   TEXT NOT NULL DEFAULT '',      -- normalizado; '' = cualquier ítem
    categoria_id    SMALLINT NOT NULL REFERENCES categoria_emision(id),
    unidad          TEXT,
    instalacion_id  BIGINT REFERENCES instalacion(id),
    creado_por      BIGINT NOT NULL REFERENCES usuario(id),
    creado_en       TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (organizacion_id, rut_emisor, item_contiene)
);
CREATE TABLE IF NOT EXISTS regla_instalacion (
    id              BIGSERIAL PRIMARY KEY,
    organizacion_id BIGINT NOT NULL REFERENCES organizacion(id),
    campo           TEXT NOT NULL CHECK (campo IN ('codigo_cliente', 'direccion', 'item')),
    valor           TEXT NOT NULL,                 -- normalizado
    rut_emisor      TEXT NOT NULL DEFAULT '',      -- '' = cualquier proveedor
    instalacion_id  BIGINT NOT NULL REFERENCES instalacion(id),
    creado_por      BIGINT NOT NULL REFERENCES usuario(id),
    creado_en       TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (organizacion_id, campo, valor, rut_emisor)
);
```
Eliminar una instalación con reglas que la usan → 409 (como hoy con registros).

### API (solo admin, `/api/v1`, sesión + CSRF)
| Método | Ruta | Respuesta |
|---|---|---|
| GET | `/reglas` | `{ proveedores: [...], instalaciones: [...] }` con nombres de categoría e instalación |
| POST / PUT / DELETE | `/reglas/proveedores[/{id}]` | 201/200/204. 400 RUT inválido, categoría o unidad inexistente, instalación ajena; 409 duplicada |
| POST / PUT / DELETE | `/reglas/instalaciones[/{id}]` | igual |
| POST | `/reglas/probar` `{ archivo, contenidoBase64 }` | Lee el XML con `lector-dte` y aplica el motor **sin guardar nada**: `{ documentos: [{ clave, tipo, folio, emisor, receptor, registros, pendientes, ignorados }], errores }`. Máx. 2 MB |

Toda creación, edición y eliminación queda en `log_auditoria` (entidad `regla`, con `tipo` proveedor/instalación).
Organización ajena → 404.

### Pantalla «Reglas de facturas» (`#/reglas`, solo admin, en el menú junto a «Conexiones»)
- Dos tablas: **Proveedores** (RUT, nombre, ítem, categoría, unidad, instalación por defecto) e
  **Instalaciones** (se reconoce por, valor, proveedor, instalación), con crear, editar y eliminar.
- **Probar con una factura:** elegir un XML → por cada documento, los registros propuestos (categoría,
  instalación, cantidad, unidad, fechas) o los motivos pendientes en lenguaje claro, cada uno con su botón
  «Crear regla» que abre el formulario rellenado (RUT y nombre del emisor, N.º de cliente, unidad del ítem).

## Tech Stack
Lo existente, sin dependencias nuevas: .NET 10, Npgsql, PostgreSQL 16, React + TypeScript, xUnit. Reutiliza
`LectorDte`, `Unidades`, `Rut` y `MotorCalculo.UnidadesAplicables`.

## Commands
```
Migración:        docker exec -i pg-huella psql -U postgres -d huella < db/14_reglas_asignacion.sql
Pruebas módulo:   dotnet test --filter "FullyQualifiedName~Asignacion|FullyQualifiedName~Reglas"
Todas:            dotnet test
Web:              cd web && npm run build
Datos de prueba:  herramientas/erp-demo/crear.sh   (XML en la vista factura_xml)
```

## Project Structure
```
db/14_reglas_asignacion.sql
src/HuellaCarbono.Api/Facturas/MotorAsignacion.cs      → motor puro + records
src/HuellaCarbono.Api/Facturas/TextoNormalizado.cs     → sin tildes/mayúsculas (compartido con reglas y motor)
src/HuellaCarbono.Api/Endpoints/ReglasEndpoints.cs     → CRUD + /reglas/probar
src/HuellaCarbono.Api/Datos/RepoReglas.cs              → carga del ContextoAsignacion (lo reutiliza procesamiento-automatico)
src/HuellaCarbono.Api/Endpoints/InstalacionesEndpoints.cs → 409 al eliminar una instalación con reglas
web/src/Reglas.tsx, componentes/FormReglaProveedor.tsx, componentes/FormReglaInstalacion.tsx, componentes/ProbarFactura.tsx
web/src/api.ts, tipos.ts, App.tsx, componentes/Marco.tsx, Historial.tsx
tests/HuellaCarbono.Api.Tests/MotorAsignacionTests.cs
tests/HuellaCarbono.Api.Integracion/ReglasTests.cs
README.md, docs/api.md, docs/dte.md
```

## Code Style
Como el resto: records inmutables, motor sin estado ni base de datos, mensajes en español que dicen qué hacer.
```csharp
// La regla más específica gana: «diésel» antes que la regla vacía del mismo proveedor.
private static ReglaProveedor? ReglaDelItem(ItemDte item, IEnumerable<ReglaProveedor> delEmisor)
{
    var texto = TextoNormalizado.De($"{item.Nombre} {item.Descripcion}");
    return delEmisor
        .Where(r => r.ItemContiene.Length == 0 || texto.Contains(r.ItemContiene, StringComparison.Ordinal))
        .OrderByDescending(r => r.ItemContiene.Length)
        .FirstOrDefault();
}
```

## Testing Strategy
- **Unitarias del motor** (`MotorAsignacionTests`, sin base): con las muestras de `Muestras/dte` y documentos
  construidos en la prueba:
  - factura de electricidad → 1 registro (kWh del ítem «energía activa»), cargo fijo ignorado, período como fechas;
  - estación con diésel y gasolina → 2 registros; dos líneas de diésel → 1 registro sumado;
  - combustible sin período → fecha de emisión en ambas fechas;
  - prioridad de instalación (cliente > ítem > dirección > defecto > única instalación) y regla del RUT antes que genérica;
  - conflicto entre reglas del mismo nivel → `instalacion_ambigua`;
  - cada motivo pendiente con su ítem; todo o nada por factura;
  - unidad de la regla usada solo si el ítem no trae una reconocible; `unidad_no_aplicable` con los factores de Chile;
  - textos con tildes y mayúsculas («DIÉSEL» coincide con «diesel»).
- **Integración** (`ReglasTests`): CRUD y validaciones (RUT, categoría, unidad, instalación de otra organización →
  400), duplicadas → 409, analista/revisor/auditor → 403, aislamiento entre organizaciones → 404, auditoría,
  `/reglas/probar` con un XML de `erp_demo` antes y después de crear las reglas, eliminar instalación con reglas → 409.
- `npm run build` sin errores; las 243 pruebas actuales siguen pasando.

## Boundaries
- **Siempre:** motor sin base de datos ni efectos; validar que categoría, unidad e instalación existan y sean de
  la organización; normalizar RUT y textos al guardar; auditar en la misma transacción; «probar» nunca guarda.
- **Preguntar antes:** reglas con expresiones regulares o extracción de cantidades desde texto libre; asignar por
  IA; reglas compartidas entre organizaciones; cambiar el criterio de «una sola instalación».
- **Nunca:** adivinar ante un conflicto o una regla faltante (siempre «por asignar» con motivo); crear registros
  desde este módulo; aceptar instalaciones o categorías de otra organización.

## Success Criteria
1. Con 4 reglas de proveedor y 5 de instalación (las de `servicio_contratado` en `erp_demo`), las 61 facturas
   de `erp_demo` dan registros propuestos sin pendientes en «Probar con una factura» (o por API).
2. Una factura de un proveedor sin regla muestra `sin_regla_proveedor` y el botón «Crear regla» abre el formulario
   con el RUT y el nombre del emisor ya puestos.
3. Ninguna regla de una organización afecta a otra, y solo el admin puede verlas o cambiarlas.
4. `dotnet test` y `npm run build` pasan.

## Open Questions
1. **«Si la organización tiene una sola instalación, esa»:** evita reglas en organizaciones pequeñas, pero es un
   comportamiento implícito. ¿Lo dejamos? (Propuesta: sí, y «Probar» lo muestra como «instalación única».)
2. **Consumo solo en el texto** (p. ej. «Consumo del período: 812 m3» sin `QtyItem`): en esta versión queda
   `sin_cantidad` y se resuelve a mano. ¿Lo dejamos para más adelante, cuando haya XML reales que lo justifiquen?
3. **RUT del receptor:** la organización no tiene RUT guardado, así que hoy no se puede comprobar que la factura
   venga dirigida a ella. Propongo agregarlo en «Mi cuenta» y verificarlo en `procesamiento-automatico`.
