# Plataforma de huella de carbono — MVP

Motor de cálculo (Alcance 1, 2 y 3) + API ASP.NET Core + PostgreSQL + frontend React.
Flujo: registros de actividad → cálculo con factores → total por alcance. Cada organización ve solo su propia información.

Incluye: registro manual e importación masiva (CSV/Excel) de actividad, cálculo con factores oficiales por país y año,
factores propios por organización, períodos que se crean, cierran y reabren desde la app, historial de auditoría,
exportación a Excel/PDF, usuarios con roles y una app móvil para terreno.

## Factores de emisión
Los factores vienen de fuentes oficiales, cargadas por las migraciones de `db/`:

| Fuente | Cubre | Script |
|---|---|---|
| DESNZ/DEFRA (Reino Unido) 2025 y 2026 | Combustibles, transporte y demás categorías | `05_factores_defra.sql`, `09_combustion_por_combustible.sql` |
| Ministerio de Energía de Chile (HuellaChile, MMA), SNIGEI-AR (Argentina), EPA eGRID (EE. UU.) | Electricidad de red | `06_factores_electricidad_paises.sql` |
| UPME (Colombia), MITECO (España), SEMARNAT/RENE (México), MIEM (Uruguay) | Electricidad de red | `07_factores_electricidad_latam_es.sql` |
| Valores entregados por el usuario | Perú | `08_factores_peru.sql` |

> **Perú está sin verificar:** sus factores no se han contrastado con el MINAM. No los uses para reportar hasta reemplazarlos por el valor oficial.

Los factores de `db/02_seed.sql` son solo datos de ejemplo para el usuario demo. Cada organización puede agregar
sus propios factores (página «Factores de emisión»); el catálogo común se mantiene con `docs/catalogo-comun.md`.

## Requisitos (macOS)
- Docker Desktop abierto
- .NET 10 SDK: `brew install --cask dotnet-sdk` (verifica con `dotnet --version`)
- Node.js 20 o superior: `brew install node` (verifica con `node --version`)

## Paso a paso

**1. Descomprimir y entrar a la carpeta**
```bash
unzip HuellaCarbono.zip && cd HuellaCarbono
```

**2. Base de datos** (en una base nueva aplica automáticamente todos los scripts de `db/`, del `01` al `14`, en orden)
```bash
docker rm -f pg-huella 2>/dev/null   # elimina el contenedor creado a mano antes, si existe
docker compose up -d
docker exec pg-huella psql -U postgres -d huella -c "select count(*) from registro_actividad;"
```
Debe devolver `4`. Para reiniciar desde cero: `docker compose down -v && docker compose up -d`.

**Si ya tenías la base creada** (los scripts de `db/` solo corren solos en una base vacía), aplica las migraciones
del `03` al `17`. Todas son idempotentes: se pueden repetir sin problema, así que basta con correr todas:
```bash
for f in db/0[3-9]_*.sql db/1[0-7]_*.sql; do
  docker exec -i pg-huella psql -U postgres -d huella -v ON_ERROR_STOP=1 < "$f" || break
done
```

| Script | Qué agrega |
|---|---|
| `03_auth.sql` | Usuarios, contraseñas y roles |
| `04_auditoria.sql` | Índices del historial de cambios |
| `05`–`08` | Factores oficiales (ver «Factores de emisión») |
| `09_combustion_por_combustible.sql` | Combustión móvil por tipo de combustible: diésel, gasolina, GLP y gas natural |
| `10_factores_organizacion.sql` | Factores propios de cada organización |
| `11_mantenimiento_catalogo.sql` | Funciones para mantener el catálogo común (guía en `docs/catalogo-comun.md`) |
| `12_logo_organizacion.sql` | Logo de la organización. **Obligatoria**: sin ella falla el ingreso |
| `13_conexiones.sql` | Conexiones con herramientas externas (página «Conexiones») |
| `14_reglas_asignacion.sql` | Reglas para convertir facturas en registros (página «Reglas de facturas») |
| `15_recepcion_facturas.sql` | Entregas: facturas recibidas de herramientas conectadas, con el archivo original |
| `16_metas_reduccion.sql` | Restricciones de las metas de reducción (una por alcance y año objetivo, porcentaje entre 0 y 100) |
| `17_evidencias.sql` | Evidencias adjuntas a los registros: el archivo, su tipo, tamaño, quién lo subió y unicidad por hash |
| `18_inventario_fuente.sql` | Inventario que informa cada fuente externa, para el estado de sincronización en «Conexiones» |
| `19_solicitud_sincronizacion.sql` | Solicitudes del botón «Sincronizar» que cada herramienta toma al consultar |
| `20_conexion_lectura.sql` | Conexiones en las que Huella lee la base de datos del cliente (tipo «lectura») |
| `21_procesamiento_facturas.sql` | Estado de cada factura recibida y su vínculo con los registros que creó |

`./iniciar.sh` solo aplica `03` y del `12` al `17` en cada arranque; las demás hay que aplicarlas a mano en una base existente.

**3. Pruebas**
```bash
dotnet test
```
Deben pasar las 478 pruebas: 27 del motor (`HuellaCarbono.Motor.Tests`), 197 de exportación, importación, llaves
de conexión, lectura de facturas electrónicas, reglas de asignación, flujo de revisión, metas y evidencias (`HuellaCarbono.Api.Tests`) y 254 de
integración de la API (`HuellaCarbono.Api.Integracion`).
Las de integración necesitan el PostgreSQL del paso 2 corriendo: crean una base temporal con los scripts de `db/`
y la borran al terminar. Para usar otra instancia: variable `HUELLA_PG_PRUEBAS` (por ejemplo
`Host=localhost;Port=5433;Username=postgres;Password=dev`).

**4. Iniciar la API** (queda en `http://localhost:5080`, en entorno Development)
```bash
dotnet run --project src/HuellaCarbono.Api
```
En el log debe aparecer `Usuario demo listo: demo@local`. Si aparece «Faltan las columnas de usuarios», aplica la migración del paso 2.

**5. Iniciar el frontend** (en otra terminal)
```bash
cd web
npm install
npm run dev
```
Abre `http://localhost:5173`.

> **Atajo:** `./iniciar.sh` hace los pasos 2, 4 y 5 en un solo comando (base, API y frontend) y deja los registros
> en `logs/`. Se detiene con Ctrl+C; `./iniciar.sh --ayuda` muestra las opciones.

**6. Ingresar**
- **Usuario demo** (solo desarrollo): `demo@local` con contraseña `Demo-huella-2025`. Tiene los datos de ejemplo.
- O pulsa **Crear cuenta**: se crea una organización nueva, vacía, con tu usuario como administrador y el período
  del año en curso. Para reportar otro año (por ejemplo el anterior o un año base), el administrador lo agrega desde «Inventario».

## Usuarios, roles y datos propios
Cada usuario pertenece a una organización y solo ve y modifica los datos de esa organización. Un recurso de otra organización responde como inexistente (404).

| Rol | Puede |
|---|---|
| Administrador | Todo lo del analista y del auditor, y además: crear períodos, cerrar y reabrir períodos, gestionar instalaciones, factores propios, datos y logo de la organización, usuarios, conexiones con herramientas externas y reglas de facturas |
| Analista | Ver, agregar, importar (CSV/Excel), editar y eliminar registros, y calcular el período |
| Auditor | Consultar el inventario y el «Historial de cambios» |
| Revisor | Consultar el inventario y llevar el flujo de revisión: marcar registros como revisados, aprobarlos o rechazarlos con un motivo (vuelven a borrador) |

- Un período **cerrado** no admite registros nuevos, importaciones, ediciones, eliminaciones ni cálculos. Solo un
  administrador lo cierra o lo reabre, y reabrir exige un motivo.
- **Revisión de registros:** borrador → revisado → aprobado, solo el revisor. Un registro revisado o aprobado se
  puede rechazar con un motivo y vuelve a borrador. Uno aprobado no se edita ni se elimina hasta rechazarlo; editar uno revisado lo
  devuelve a borrador. Cada paso queda en el historial. El revisor puede seleccionar varios registros
  (casillas en la tabla) y marcarlos revisados o aprobarlos de una vez. El cierre del período no exige registros aprobados.
- Solo se pueden editar o eliminar registros en borrador o revisados.
- **Evidencias:** cada registro puede llevar archivos de respaldo (factura, boleta, foto del medidor, XML del DTE;
  PDF, imágenes o XML hasta 10 MB, máximo 20). Todos los roles los ven y descargan, también desde «¿De dónde sale?»;
  admin y analista los adjuntan con el período abierto, y los eliminan solo si el registro no está aprobado. Un
  registro con evidencias no se puede eliminar.
- **Análisis** (todos los roles): evolución mensual por alcance, emisiones por instalación y por categoría. Solo
  cuentan los registros calculados; una factura que abarca dos meses se reparte según los días de cada uno.
- **Año base y metas de reducción:** el administrador elige el año base (un año con período; una cuenta nueva parte
  con el año en curso) y define metas por alcance o sobre el total («reducir 42 % al 2030»). «Análisis» compara cada
  período con el año base y muestra si cada meta va en camino según una trayectoria lineal.

- El administrador crea usuarios con una **contraseña temporal**: la persona debe cambiarla en su primer ingreso, antes de ver cualquier dato.
- No hay recuperación por correo: si alguien olvida su contraseña, un administrador la restablece desde «Usuarios».
- Siempre debe quedar al menos un administrador activo.
- Al cambiar la contraseña, el rol o desactivar una cuenta, las sesiones abiertas de esa persona se cierran.
- Cada cambio de usuarios, registros (crear, editar, eliminar), cálculos y períodos (crear, cerrar, reabrir) queda en
  `log_auditoria` y se ve en «Historial de cambios», con descarga a Excel y PDF (nunca se guardan contraseñas).

## Conexiones con herramientas externas
Un administrador autoriza a una herramienta (ERP, CRM, base de datos, script, Zapier, Make, n8n, Power Automate)
a enviar datos a su organización desde **«Conexiones»**: crea la conexión, copia la URL y la llave secreta (se
muestra una sola vez) y la configura en la herramienta. La herramienta envía la llave en la cabecera
`Authorization: Bearer <llave>`; para probarla:
```bash
curl -H "Authorization: Bearer hc_…" http://localhost:5080/entrada/ping
```
Responde con el nombre de la organización y de la conexión.

- Solo se guarda el hash de la llave. Si se pierde o se filtra, **rótala** (la anterior deja de valer al instante)
  o **revoca** la conexión (definitivo).
- Las rutas `/entrada/*` solo aceptan llaves y el resto de la API solo acepta la sesión del navegador.
- Límites: 10 conexiones activas por organización, 120 peticiones por minuto por conexión
  (`Entrada:PeticionesPorMinuto`) y 30 llaves inválidas por minuto por IP (`Entrada:LlavesInvalidasPorMinuto`).
- En producción fija la URL pública que se muestra al crear la conexión con `Entrada:UrlPublica`
  (por ejemplo `https://huella.miempresa.cl`). Zapier o Make no pueden llegar a `localhost`: en desarrollo prueba
  con curl o con n8n en tu equipo.
- Lo que envíe cada conexión figura en el historial con el nombre de la conexión como autor.

### Estado de la conexión y sincronización
En «Conexiones» cada herramienta muestra si está **conectada** (usó la llave en las últimas 24 h) y si está
**sincronizada**: «Ver estado» abre un panel con el último contacto, cuántas facturas de la fuente están al día en
Huella, cuáles faltan, cuáles cambiaron en la fuente sin reenviarse, cuáles fueron rechazadas y las últimas
entregas. Se actualiza solo cada 30 s. Huella no se conecta a la base del cliente: para comparar, la herramienta
informa su inventario (clave `RUT/tipo/folio` y SHA-256 de cada archivo) en `POST /entrada/inventario`, por ejemplo
al terminar cada envío, como hace `herramientas/erp-demo/enviar.sh`. Spec: `SPEC-estado-conexiones.md`.

El botón **«Sincronizar»** (por conexión, en el panel o «Sincronizar todas») deja una solicitud: la herramienta la
toma al consultar `POST /entrada/solicitud/tomar` cada pocos segundos, envía lo pendiente y avisa el resultado
(`POST /entrada/solicitud/{id}/terminar`). El panel muestra el avance. Ejemplo: `herramientas/erp-demo/agente.sh`.

### Conexiones de lectura: Huella lee la base del cliente
Al crear una conexión se elige el tipo: **«La herramienta envía»** (llave, lo anterior) o **«Huella lee la base de
datos»**. En la segunda, el cliente crea en su PostgreSQL una vista `huella_facturas (rut_emisor, tipo_dte, folio,
xml, actualizada_en)` y un usuario que solo puede leerla; el admin ingresa los datos de acceso, aprieta «Probar
conexión» y Huella lee sola cada hora (configurable de 15 min a 1 día) o al apretar «Sincronizar», sin instalar nada
del lado del cliente. La contraseña se guarda cifrada (ASP.NET Data Protection) y nunca se devuelve.

- En producción solo se aceptan bases accesibles desde internet: las direcciones privadas, locales y de metadatos de la
  nube se rechazan (`Lectura:PermitirRedesPrivadas`, activado por defecto solo en desarrollo).
- **Antes de producción** hay que persistir las llaves de Data Protection (cambio pendiente): si se pierden al
  reiniciar el contenedor, se cierran las sesiones y las contraseñas guardadas ya no se pueden descifrar.
- Para probar con `erp_demo`: tipo «Huella lee la base de datos», host `localhost`, puerto `5432`, base `erp_demo`,
  usuario `huella_lector`, contraseña `lector-dev`.

### Enviar facturas
La herramienta envía cada factura (XML del SII, o PDF, que por ahora solo se guarda) a `POST /entrada/facturas`:
```bash
curl -H "Authorization: Bearer hc_…" -H "Content-Type: application/xml" -H "X-Archivo: factura-1001.xml" \
     --data-binary @factura-1001.xml http://localhost:5080/entrada/facturas
```
También acepta `multipart/form-data` (campo de archivo, lo habitual en Make, Zapier o Power Automate) y JSON
`{ "archivo": "f.xml", "contenidoBase64": "…" }`. Responde `201` con el N.º de entrega y los documentos leídos,
o `422` si el archivo no es una factura (queda registrado igual). Reenviar el mismo archivo no duplica nada:
devuelve la misma entrega con `repetida: true`. Máximo 2 MB por archivo. Ejemplo completo con una base de datos:
`herramientas/erp-demo/enviar.sh`.

### De la factura al registro (procesamiento automático)
Cada factura que llega (por envío o por lectura) se convierte sola, en segundo plano, en registros de actividad
según las «Reglas de facturas»: se crea el registro en borrador en el período del año del consumo, se calcula, la
factura queda como evidencia y el historial muestra la conexión como autora. Si la factura cambia, se actualiza su
registro (vuelve a borrador). Lo que no se puede registrar queda con el motivo en «Conexiones» → «Ver estado»:
- **Por asignar:** falta la regla del proveedor o de la instalación, la unidad no sirve, no existe el período, o es
  una nota de crédito o débito (se ajustan a mano).
- **Rechazada:** período cerrado, el registro ya está aprobado, o la factura ya se registró a mano.

Al crear o cambiar una regla, crear o reabrir un período, o con «Reprocesar», esas facturas vuelven a procesarse.

### Reglas de facturas
En **«Reglas de facturas»** el administrador indica cómo convertir las facturas electrónicas de cada proveedor en
registros: qué **categoría** son y qué **ítem** trae el consumo (por RUT del proveedor), y a qué **instalación**
corresponden (por N.º de cliente, texto del ítem o dirección). Con **«Probar con una factura»** se sube un XML del
SII y se ve qué registros se crearían o qué regla falta, sin guardar nada. Para probar con datos de ejemplo:
`herramientas/erp-demo/` (base `erp_demo`, vista `factura_xml`).

La recepción automática de facturas se está construyendo por módulos: ver `MAPA-facturas-automaticas.md`.

## Seguridad: qué incluye y qué falta
Incluye: contraseñas con PBKDF2-SHA256 (600.000 iteraciones, sal aleatoria), sesión en cookie `HttpOnly` y `SameSite=Strict` (el JavaScript de la página nunca ve el token), cabecera obligatoria contra CSRF en toda petición que modifica datos, bloqueo de 15 minutos tras 5 intentos fallidos, límite de 10 intentos por minuto por IP en login/registro/cambio de clave, y mensajes de error idénticos para «correo inexistente» y «contraseña incorrecta».

Antes de publicarlo en internet:
- Servirlo por **HTTPS** y cambiar `CookieSecurePolicy.SameAsRequest` por `Always` en `Program.cs`.
- Desactivar el registro abierto con `"Auth": { "RegistroAbierto": false }` si no quieres cuentas nuevas públicas.
- La contraseña del usuario demo es solo para desarrollo (no se crea fuera de Development). Cámbiala con `dotnet user-secrets set "Auth:ClaveDemo" "otra-clave-larga" --project src/HuellaCarbono.Api` o elimina ese usuario.
- Falta: segundo factor (2FA), recuperación por correo, y cerrar sesión en el servidor (la cookie es independiente del servidor: «Cerrar sesión» la borra del navegador, pero una cookie copiada seguiría valiendo hasta 8 horas o hasta que cambie la contraseña o el rol de esa persona).
- Detrás de un proxy, el límite por IP necesita configurar `ForwardedHeaders` para ver la IP real.

## Probar la API con curl
Toda petición que modifica datos exige la cabecera `X-Requested-With: huella-web`, y las rutas protegidas exigen la cookie de sesión:
```bash
curl -c cookies.txt -X POST http://localhost:5080/api/v1/auth/login \
  -H "Content-Type: application/json" -H "X-Requested-With: huella-web" \
  -d '{"email":"demo@local","clave":"Demo-huella-2025"}'

curl -b cookies.txt "http://localhost:5080/api/v1/registros?periodo=1"
curl -b cookies.txt -X POST -H "X-Requested-With: huella-web" http://localhost:5080/api/v1/periodos/1/calcular
curl -b cookies.txt "http://localhost:5080/api/v1/dashboard/resumen?periodo=1"
```
Resultado esperado del resumen en una base nueva: Alcance 1 = 3,669 tCO2e, Alcance 2 = 1,234, Alcance 3 = 0,700, total 5,603.
Si tu base no tiene las migraciones `05`–`09`, el resultado será distinto (usa solo los factores de ejemplo). Sin la cookie las rutas responden `401`.

## Problemas frecuentes
- **`Connection refused` en el 5432:** Docker Desktop no está abierto o el contenedor no corre (`docker ps`). Si otro proceso usa el puerto (`lsof -i :5432`), cambia `"5432:5432"` por `"5433:5432"` en `docker-compose.yml` y `Port=5433` en `src/HuellaCarbono.Api/appsettings.json`.
- **No puedo ingresar con el usuario demo:** comprueba que la API arrancó en Development (`Usuario demo listo` en el log) y que aplicaste `db/03_auth.sql` y `db/12_logo_organizacion.sql`. Si ya intentaste varias veces con una clave incorrecta, la cuenta se bloquea 15 minutos.
- **El frontend dice «No se pudo conectar con la API»:** la API no está corriendo en el puerto 5080. Si cambiaste el puerto, actualiza el `proxy` en `web/vite.config.ts`.
- **Error 404/405 en el frontend:** estás ejecutando una versión antigua de la API; reinicia la API con el código actual.
- **Faltan categorías o factores (registros «sin factor»):** la base es anterior a las migraciones `05`–`10`; aplícalas (paso 2).
- **Fallan las pruebas de integración con `Connection refused`:** el PostgreSQL no está corriendo (`docker compose up -d`) o está en otro puerto (`HUELLA_PG_PRUEBAS`).
- **`vite: command not found`:** falta `npm install` dentro de `web/`.
- **No resuelve el paquete `Npgsql` 10.\*:** en `HuellaCarbono.Api.csproj` cambia `Version="10.*"` por `"9.*"`.
- **Puerto 5080 ocupado:** cambia la URL en `src/HuellaCarbono.Api/Program.cs` (`UseUrls`) y en `web/vite.config.ts`.
- Los registros sin factor aplicable aparecen señalados en el panel y en `sinFactor` de la respuesta de `/calcular`.

## Estructura
- `db/` esquema, datos de ejemplo y migraciones (`01`–`17`, ver paso 2)
- `src/HuellaCarbono.Motor` motor de cálculo (sin dependencias)
- `src/HuellaCarbono.Api` API (Npgsql directo, sin ORM): `Seguridad/` (contraseñas, validaciones, sesión), `Datos/`,
  `Endpoints/`, `Importacion/` (CSV/Excel), `Exportacion/` (Excel/PDF)
- `tests/HuellaCarbono.Motor.Tests` pruebas del motor
- `tests/HuellaCarbono.Api.Tests` pruebas de importación y exportación
- `tests/HuellaCarbono.Api.Integracion` pruebas de la API contra una base PostgreSQL temporal
- `web/` frontend (Vite + React + TypeScript)
- `mobile/` app móvil (Expo)
- `iniciar.sh` arranca base, API y frontend con un comando
- `docs/dte.md` lectura de facturas electrónicas (DTE del SII) y cómo agregar muestras
- `docs/api.md` diseño de la API (lo implementado es un subconjunto); `docs/catalogo-comun.md` mantenimiento del catálogo común de factores

## App móvil
En `mobile/` está la app para iOS y Android (Expo) para el trabajo de terreno: consultar el inventario y
registrar actividad. Cómo ejecutarla: `mobile/README.md`.

