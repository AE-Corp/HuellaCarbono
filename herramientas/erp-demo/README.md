# ERP de prueba (`erp_demo`)

Base PostgreSQL que simula el sistema de un cliente: las facturas electrónicas (DTE del SII) que recibió
**Demo SpA** durante 2025. Sirve para probar las conexiones y, cuando estén los módulos de
`MAPA-facturas-automaticas.md`, el envío automático de facturas. **Todos los datos son ficticios.**

## Crear o recrear
```bash
herramientas/erp-demo/crear.sh
```
Usa el contenedor `pg-huella` y borra y vuelve a crear solo la base `erp_demo` (no toca `huella`).
Los datos salen de `generar.py` (semilla fija: siempre las mismas facturas).

## Abrirla en DBeaver
Nueva conexión → PostgreSQL:

| Campo | Valor |
|---|---|
| Host | `localhost` |
| Puerto | `5432` |
| Base de datos | `erp_demo` |
| Usuario / contraseña | `postgres` / `dev` |

En la pestaña PostgreSQL, marca «Show all databases» si quieres ver también `huella` en la misma conexión.

## Qué contiene
| Objeto | Para qué |
|---|---|
| `proveedor` | 4 proveedores: electricidad, diésel, gasolina y gas natural |
| `servicio_contratado` | N.º de cliente (`CdgIntRecep` del DTE) → instalación de Huella Carbono |
| `factura` | 60 facturas (tipo 33) de ene–dic 2025 y 1 nota de crédito (61) que corrige marzo. Columna `xml` con el DTE en ISO-8859-1 |
| `factura_pendiente` (vista) | Facturas por enviar (`enviada_en` nulo): lo que una integración mandaría |
| `factura_xml` (vista) | El XML como texto, para leerlo |

Al **modificar** una factura (cantidad, total o XML) un trigger la marca como pendiente otra vez: así se
simula «se actualizó la factura».

## Probar las reglas de facturas
Exporta los XML a archivos y súbelos en «Reglas de facturas» → «Probar con una factura»:
```bash
herramientas/erp-demo/exportar_xml.sh     # deja 61 archivos en herramientas/erp-demo/xml/
```
Con estas reglas las 61 facturas dan registros sin pendientes:

| Proveedor (RUT) | Ítem contiene | Categoría |
|---|---|---|
| 76111111-6 | energia activa | Electricidad adquirida |
| 76333333-7 | diesel | Combustión móvil · Diésel |
| 76444444-2 | gasolina | Combustión móvil · Gasolina |
| 96555555-2 | gas natural | Combustión móvil · Gas natural (GNV) |

Y una regla de instalación «N.º de cliente» por cada fila de `servicio_contratado`.

## Probar la conexión hoy
Por ahora Huella Carbono solo expone la prueba de la llave. Crea una conexión en la app («Conexiones»,
como administrador del usuario demo) y:
```bash
curl -H "Authorization: Bearer <llave>" http://localhost:5080/entrada/ping
```
El envío de facturas (`POST /entrada/facturas`) llega con el módulo `recepcion-facturas`.
