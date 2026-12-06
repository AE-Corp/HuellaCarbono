# Huella Carbono

Plataforma para medir la **huella de carbono corporativa** (Alcance 1, 2 y 3): registra la actividad de cada
instalación, la calcula con factores de emisión oficiales por país y año, y entrega el inventario por alcance con
trazabilidad completa. Las facturas electrónicas de los proveedores (DTE del SII de Chile) pueden llegar solas desde
el ERP del cliente y convertirse en registros sin digitar nada.

**Stack:** .NET 10 (ASP.NET Core minimal APIs, Npgsql sin ORM) · PostgreSQL 16 · React + TypeScript + Vite ·
Expo (app móvil) · xUnit.

## Funcionalidades

**Inventario de emisiones**
- Registro manual e importación masiva (CSV/Excel) de datos de actividad, por instalación y período.
- Cálculo con factores oficiales (DESNZ/DEFRA, Ministerio de Energía de Chile, EPA eGRID, UPME, MITECO, SEMARNAT y
  otros) y factores propios de cada organización.
- Flujo de revisión (borrador → revisado → aprobado), cierre y reapertura de períodos, evidencias adjuntas a cada
  registro y «¿De dónde sale?» para rastrear cada cifra hasta su factor y su fuente.
- Análisis: evolución mensual por alcance, emisiones por instalación y categoría, año base y metas de reducción.
- Exportación a Excel y PDF, historial de auditoría de cada cambio y app móvil para terreno.

**Facturas automáticas** (detalle en [`MAPA-facturas-automaticas.md`](MAPA-facturas-automaticas.md))
- **Conexiones de envío:** un ERP, script, Zapier, Make o n8n envía las facturas con una llave secreta.
- **Conexiones de lectura:** Huella lee las facturas de una base PostgreSQL del cliente con un usuario de solo
  lectura, sin instalar nada del lado del cliente.
- **Estado y sincronización:** panel por conexión con el último contacto, qué falta, qué cambió en la fuente y un
  botón «Sincronizar».
- **Procesamiento automático:** cada factura se convierte en registros calculados según las «Reglas de facturas»;
  lo que no se puede registrar queda «por asignar» con el motivo.
- **Facturas recibidas:** lista de todo lo que llegó, con filtros, el archivo original y, para lo «por asignar», la
  regla que falta, que se crea desde ahí con los datos de la factura.

**Multiorganización y seguridad:** cada usuario ve solo los datos de su organización, con cuatro roles
(administrador, analista, revisor y auditor), sesiones por cookie `HttpOnly` y protección contra CSRF y fuerza bruta.

## Inicio rápido

Requisitos: [Docker Desktop](https://www.docker.com/products/docker-desktop/) abierto,
[.NET 10 SDK](https://dotnet.microsoft.com/download) y [Node.js](https://nodejs.org/) 20 o superior.
En macOS: `brew install --cask dotnet-sdk` y `brew install node`.

```bash
git clone https://github.com/AE-Corp/HuellaCarbono.git
cd HuellaCarbono
./iniciar.sh
```

`iniciar.sh` levanta la base de datos (Docker), la API y el frontend, aplica las migraciones y deja los registros en
`logs/`. Se detiene con Ctrl+C; `./iniciar.sh --ayuda` muestra las opciones.

Abre <http://localhost:5173> e ingresa con el **usuario demo** (solo desarrollo): `demo@local` /
`Demo-huella-2025`. También puedes pulsar **Crear cuenta**: se crea una organización vacía con tu usuario como
administrador y el período del año en curso.

| Servicio | Dirección |
|---|---|
| Aplicación web | <http://localhost:5173> |
| API | <http://localhost:5080> (salud: `/salud`) |
| PostgreSQL | `localhost:5432`, base `huella`, usuario `postgres` / `dev` |

## Instalación paso a paso

Si prefieres levantar cada pieza por separado:

**1. Base de datos.** En una base vacía, Docker aplica todos los scripts de `db/` en orden (`01` a `21`).
```bash
docker compose up -d
docker exec pg-huella psql -U postgres -d huella -c "select count(*) from registro_actividad;"   # debe devolver 4
```
Para empezar de cero: `docker compose down -v && docker compose up -d`.

**2. API** (en `http://localhost:5080`, entorno Development). En el log debe aparecer `Usuario demo listo: demo@local`.
```bash
dotnet run --project src/HuellaCarbono.Api
```

**3. Frontend** (en otra terminal). El proxy de Vite reenvía `/api` a la API, así que no hace falta configurar CORS.
```bash
cd web
npm install
npm run dev
```

**Si ya tenías una base creada:** los scripts de `db/` solo corren solos en una base vacía. Todas las migraciones son
idempotentes, así que basta con aplicarlas todas de nuevo (`iniciar.sh` aplica en cada arranque la `03` y de la `12`
en adelante):
```bash
for f in db/0[3-9]_*.sql db/[12][0-9]_*.sql; do
  docker exec -i pg-huella psql -U postgres -d huella -v ON_ERROR_STOP=1 < "$f" || break
done
```

<details>
<summary>Qué agrega cada migración</summary>

| Script | Qué agrega |
|---|---|
| `01_schema.sql`, `02_seed.sql` | Esquema base y datos de ejemplo del usuario demo |
| `03_auth.sql` | Usuarios, contraseñas y roles |
| `04_auditoria.sql` | Índices del historial de cambios |
| `05`–`08` | Factores oficiales (ver «Factores de emisión») |
| `09_combustion_por_combustible.sql` | Combustión móvil por tipo de combustible: diésel, gasolina, GLP y gas natural |
| `10_factores_organizacion.sql` | Factores propios de cada organización |
| `11_mantenimiento_catalogo.sql` | Funciones para mantener el catálogo común (guía en `docs/catalogo-comun.md`) |
| `12_logo_organizacion.sql` | Logo de la organización. **Obligatoria**: sin ella falla el ingreso |
| `13_conexiones.sql` | Conexiones con herramientas externas |
| `14_reglas_asignacion.sql` | Reglas para convertir facturas en registros |
| `15_recepcion_facturas.sql` | Facturas recibidas de herramientas conectadas, con el archivo original |
| `16_metas_reduccion.sql` | Metas de reducción (una por alcance y año objetivo) |
| `17_evidencias.sql` | Evidencias adjuntas a los registros |
| `18_inventario_fuente.sql` | Inventario que informa cada fuente externa (estado de sincronización) |
| `19_solicitud_sincronizacion.sql` | Solicitudes del botón «Sincronizar» |
| `20_conexion_lectura.sql` | Conexiones en las que Huella lee la base de datos del cliente |
| `21_procesamiento_facturas.sql` | Estado de cada factura recibida y su vínculo con los registros que creó |
| `22_notas_credito_debito.sql` | Documento que corrige cada nota de crédito o débito, para aplicarla sola |

</details>

## Pruebas

```bash
dotnet test           # API y motor
cd web && npm run build   # tipos y compilación del frontend
```
Son 506 pruebas: 27 del motor de cálculo (`HuellaCarbono.Motor.Tests`), 207 unitarias de la API
(`HuellaCarbono.Api.Tests`: importación, exportación, lectura de DTE, reglas, revisión, metas, evidencias, red
permitida…) y 272 de integración (`HuellaCarbono.Api.Integracion`).

Las de integración necesitan el PostgreSQL corriendo: crean una base temporal con los scripts de `db/` y la borran
al terminar. Para usar otra instancia: variable `HUELLA_PG_PRUEBAS` (por ejemplo
`Host=localhost;Port=5433;Username=postgres;Password=dev`).

## Factores de emisión

Los factores vienen de fuentes oficiales y los cargan las migraciones de `db/`:

| Fuente | Cubre | Script |
|---|---|---|
| DESNZ/DEFRA (Reino Unido) 2025 y 2026 | Combustibles, transporte y demás categorías | `05_factores_defra.sql`, `09_combustion_por_combustible.sql` |
| Ministerio de Energía de Chile (HuellaChile, MMA), SNIGEI-AR (Argentina), EPA eGRID (EE. UU.) | Electricidad de red | `06_factores_electricidad_paises.sql` |
| UPME (Colombia), MITECO (España), SEMARNAT/RENE (México), MIEM (Uruguay) | Electricidad de red | `07_factores_electricidad_latam_es.sql` |
| Valores entregados por el usuario | Perú | `08_factores_peru.sql` |

> [!WARNING]
> **Los factores de Perú no están verificados** contra el MINAM. No los uses para reportar hasta reemplazarlos por
> el valor oficial.

Los factores de `db/02_seed.sql` son solo datos de ejemplo. Cada organización puede agregar sus propios factores
(página «Factores de emisión»); el catálogo común se mantiene con [`docs/catalogo-comun.md`](docs/catalogo-comun.md).

## Usuarios y roles

Cada usuario pertenece a una organización y solo ve y modifica los datos de esa organización: un recurso de otra
organización responde como inexistente (404).

| Rol | Puede |
|---|---|
| Administrador | Todo lo del analista y del auditor, y además: períodos (crear, cerrar, reabrir), instalaciones, factores propios, datos y logo de la organización, usuarios, conexiones y reglas de facturas |
| Analista | Ver, agregar, importar, editar y eliminar registros, y calcular el período |
| Revisor | Consultar el inventario y llevar el flujo de revisión: marcar como revisados, aprobar o rechazar con un motivo |
| Auditor | Consultar el inventario y el «Historial de cambios» |

- **Períodos:** uno cerrado no admite registros nuevos, importaciones, ediciones ni cálculos. Reabrirlo exige un
  motivo.
- **Revisión:** solo se editan o eliminan registros en borrador o revisados. Editar uno revisado lo devuelve a
  borrador; uno aprobado no se toca hasta rechazarlo. El revisor puede revisar o aprobar varios a la vez.
- **Evidencias:** PDF, imágenes o XML de hasta 10 MB (máximo 20 por registro). Un registro con evidencias no se
  puede eliminar.
- **Análisis:** solo cuentan los registros calculados; una factura que abarca dos meses se reparte según los días de
  cada uno.
- **Cuentas:** el administrador crea usuarios con una contraseña temporal que se cambia en el primer ingreso. No hay
  recuperación por correo: un administrador la restablece. Siempre queda al menos un administrador activo.
- **Historial:** cada cambio de usuarios, registros, cálculos, períodos, conexiones y reglas queda en `log_auditoria`
  y se ve en «Historial de cambios», con descarga a Excel y PDF.

## Facturas automáticas

### Conexiones de envío
Un administrador crea la conexión en **«Conexiones»**, copia la URL y la llave secreta (se muestra una sola vez) y
la configura en la herramienta, que envía cada factura (XML del SII o PDF) con la llave:

```bash
curl -H "Authorization: Bearer hc_…" http://localhost:5080/entrada/ping      # prueba la llave

curl -H "Authorization: Bearer hc_…" -H "Content-Type: application/xml" -H "X-Archivo: factura-1001.xml" \
     --data-binary @factura-1001.xml http://localhost:5080/entrada/facturas
```

- También acepta `multipart/form-data` (lo habitual en Make, Zapier o Power Automate) y JSON
  `{ "archivo": "f.xml", "contenidoBase64": "…" }`. Máximo 2 MB por archivo.
- Reenviar el mismo archivo no duplica nada.
- Solo se guarda el hash de la llave. Si se pierde o se filtra, se **rota** o se **revoca**.
- Las rutas `/entrada/*` solo aceptan llaves y el resto de la API solo la sesión del navegador.
- Límites: 10 conexiones activas por organización, 120 peticiones por minuto por conexión y 30 llaves inválidas por
  minuto por IP.
- En producción, fija la URL pública con `Entrada:UrlPublica`.

### Conexiones de lectura
Con el tipo **«Huella lee la base de datos»**, el cliente crea en su PostgreSQL una vista
`huella_facturas (rut_emisor, tipo_dte, folio, xml, actualizada_en)` y un usuario que solo puede leerla. El admin
ingresa los datos de acceso, aprieta «Probar conexión», y Huella lee sola cada hora (de 15 min a 1 día) o al apretar
«Sincronizar».

- Las lecturas son de solo lectura, con tiempo límite y un máximo de filas.
- La contraseña se guarda cifrada y nunca se devuelve.
- En producción solo se aceptan bases accesibles desde internet: se rechazan las direcciones privadas, locales y de
  metadatos de la nube (`Lectura:PermitirRedesPrivadas`, activado solo en desarrollo).

### Estado, sincronización y procesamiento
- **«Ver estado»** muestra el último contacto, cuántas facturas de la fuente están al día en Huella, cuáles faltan,
  cuáles cambiaron sin reenviarse y las últimas entregas. En las conexiones de envío, la herramienta informa su
  inventario en `POST /entrada/inventario`.
- **«Sincronizar»** deja una solicitud: en las conexiones de lectura, Huella lee al instante; en las de envío, la
  herramienta la toma al consultar `POST /entrada/solicitud/tomar`.
- **Procesamiento automático:** cada factura se convierte en registros según las **«Reglas de facturas»** (categoría
  e ítem por RUT del proveedor; instalación por N.º de cliente, ítem o dirección). El registro queda en borrador y
  calculado, con la factura como evidencia y la conexión como autora en el historial. Si la factura cambia, se
  actualiza su registro.
- **Notas de crédito y débito** se aplican solas a la factura que corrigen: anulan sus registros, restan o suman las
  cantidades de sus ítems, o no cambian nada si solo corrigen texto o montos en pesos. Si llegan antes que la factura,
  esperan y se aplican cuando llega.
- **Lo que no se puede registrar** queda **por asignar** (falta una regla o el período, o una nota no se puede aplicar)
  o **rechazado** (período cerrado, registro ya aprobado o factura registrada a mano). Se reintenta al cambiar
  las reglas o los períodos, o con «Reprocesar».
- **«Probar con una factura»** (en «Reglas de facturas») muestra qué registros saldrían de un XML, sin guardar nada.
- **«Facturas recibidas»** lista cada archivo recibido y qué pasó con cada factura (registrada, en cola, por asignar,
  rechazada), con filtros por estado, conexión y folio. «Resolver» aplica las reglas actuales al archivo, muestra qué
  falta y abre la regla ya rellenada; al guardarla, la factura se procesa sola. El original se puede descargar.
- **Ejemplos de envío** para curl, n8n, Make y Power Automate en el panel de la llave nueva y en «Ver estado».

### ERP de prueba
[`herramientas/erp-demo/`](herramientas/erp-demo/README.md) crea la base `erp_demo`: un ERP ficticio con las facturas
de 2025 de Demo SpA. Incluye ejemplos de las dos formas de conectarlo:
- `enviar.sh` envía las facturas y `agente.sh` responde al botón «Sincronizar».
- Para el modo lectura, usa `localhost:5432`, base `erp_demo`, usuario `huella_lector` / `lector-dev`.

## API

La API vive bajo `/api/v1` (sesión del navegador) y `/entrada` (llave de conexión). El diseño completo está en
[`docs/api.md`](docs/api.md). Toda petición que modifica datos exige la cabecera `X-Requested-With: huella-web`:

```bash
curl -c cookies.txt -X POST http://localhost:5080/api/v1/auth/login \
  -H "Content-Type: application/json" -H "X-Requested-With: huella-web" \
  -d '{"email":"demo@local","clave":"Demo-huella-2025"}'

curl -b cookies.txt "http://localhost:5080/api/v1/registros?periodo=1"
curl -b cookies.txt -X POST -H "X-Requested-With: huella-web" http://localhost:5080/api/v1/periodos/1/calcular
curl -b cookies.txt "http://localhost:5080/api/v1/dashboard/resumen?periodo=1"
```
En una base nueva, el resumen da Alcance 1 = 3,669 tCO2e, Alcance 2 = 1,234 y Alcance 3 = 0,700 (total 5,603).

## Seguridad

**Incluye:**
- Contraseñas con PBKDF2-SHA256 (600.000 iteraciones, sal aleatoria).
- Sesión en cookie `HttpOnly` y `SameSite=Strict`, y cabecera obligatoria contra CSRF.
- Bloqueo de 15 minutos tras 5 intentos fallidos y límite de 10 intentos por minuto por IP.
- Mensajes de error idénticos para «correo inexistente» y «contraseña incorrecta».
- Llaves de conexión guardadas solo como hash y contraseñas de conexiones de lectura cifradas.
- Bloqueo de redes internas en las conexiones de lectura.

**Antes de publicarlo en internet:**
- Servirlo por **HTTPS** y cambiar `CookieSecurePolicy.SameAsRequest` por `Always` en `Program.cs`.
- **Persistir las llaves de ASP.NET Data Protection.** Hoy no se configuran; en un contenedor se perderían al
  reiniciar, lo que cerraría las sesiones y dejaría ilegibles las contraseñas de las conexiones de lectura.
- Desactivar el registro abierto con `"Auth": { "RegistroAbierto": false }` si no quieres cuentas públicas.
- El usuario demo solo existe en Development. Cambia su contraseña con
  `dotnet user-secrets set "Auth:ClaveDemo" "otra-clave-larga" --project src/HuellaCarbono.Api` o elimínalo.
- Detrás de un proxy, configurar `ForwardedHeaders` para que el límite por IP vea la IP real.

**Falta:** segundo factor (2FA), recuperación de contraseña por correo y cierre de sesión en el servidor (una cookie
copiada sigue valiendo hasta 8 horas, o hasta que cambie la contraseña o el rol de esa persona).

## Estructura del repositorio

```
db/                          esquema, datos de ejemplo y migraciones (01–21)
src/HuellaCarbono.Motor/     motor de cálculo, sin dependencias
src/HuellaCarbono.Api/       API: Endpoints/, Datos/, Seguridad/, Facturas/ (DTE, reglas, conexiones,
                             procesamiento), Importacion/ (CSV/Excel), Exportacion/ (Excel/PDF)
tests/                       pruebas del motor, unitarias de la API e integración contra PostgreSQL
web/                         frontend (Vite + React + TypeScript)
mobile/                      app móvil (Expo), ver mobile/README.md
herramientas/erp-demo/       ERP ficticio para probar las conexiones
docs/                        API (api.md), facturas electrónicas (dte.md), catálogo de factores (catalogo-comun.md)
MAPA-facturas-automaticas.md mapa de los módulos de facturas automáticas
iniciar.sh                   arranca base, API y frontend con un comando
```

## App móvil

En [`mobile/`](mobile/README.md) está la app para iOS y Android (Expo) para el trabajo de terreno: consultar el
inventario, registrar actividad y descargar el informe en PDF o Excel, con la misma cuenta y la misma API que la
web.

## Problemas frecuentes

- **`Connection refused` en el 5432:** Docker Desktop no está abierto o el contenedor no corre (`docker ps`). Si
  otro proceso usa el puerto (`lsof -i :5432`), cambia `"5432:5432"` por `"5433:5432"` en `docker-compose.yml` y
  `Port=5433` en `src/HuellaCarbono.Api/appsettings.json`.
- **No puedo ingresar con el usuario demo:** comprueba que la API arrancó en Development (`Usuario demo listo` en el
  log) y que la base tiene las migraciones `03` y `12`. Tras varios intentos fallidos, la cuenta se bloquea 15 minutos.
- **«No se pudo conectar con la API» o errores 404/405 en el frontend:** la API no corre en el puerto 5080 o es una
  versión antigua; reiníciala con el código actual.
- **Registros «sin factor»:** la base es anterior a las migraciones `05`–`10`; aplícalas.
- **Fallan las pruebas de integración con `Connection refused`:** el PostgreSQL no está corriendo
  (`docker compose up -d`) o está en otro puerto (`HUELLA_PG_PRUEBAS`).
- **`vite: command not found`:** falta `npm install` dentro de `web/`.
- **Puerto 5080 ocupado:** cambia la URL en `src/HuellaCarbono.Api/Program.cs` (`UseUrls`) y el `proxy` de
  `web/vite.config.ts`.
- **Una factura no crea registros:** «Conexiones» → «Ver estado» muestra el motivo de cada una. Lo habitual es que
  falte una regla en «Reglas de facturas» o que el período no exista o esté cerrado.
