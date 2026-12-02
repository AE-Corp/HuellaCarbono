# Plataforma de huella de carbono — MVP

Motor de cálculo (Alcance 1, 2 y 3) + API ASP.NET Core + PostgreSQL + frontend React.
Flujo: registros de actividad → cálculo con factores → total por alcance. Cada organización ve solo su propia información.

> Los factores de emisión de `db/02_seed.sql` son **ilustrativos** y solo cubren Chile. Reemplázalos por una fuente oficial (DEFRA, IPCC, factor de red eléctrica nacional) antes de reportar emisiones reales.

## Requisitos (macOS)
- Docker Desktop abierto
- .NET 10 SDK: `brew install --cask dotnet-sdk` (verifica con `dotnet --version`)
- Node.js 20 o superior: `brew install node` (verifica con `node --version`)

## Paso a paso

**1. Descomprimir y entrar a la carpeta**
```bash
unzip HuellaCarbono.zip && cd HuellaCarbono
```

**2. Base de datos** (aplica `db/01_schema.sql`, `02_seed.sql` y `03_auth.sql` automáticamente en una base nueva)
```bash
docker rm -f pg-huella 2>/dev/null   # elimina el contenedor creado a mano antes, si existe
docker compose up -d
docker exec pg-huella psql -U postgres -d huella -c "select count(*) from registro_actividad;"
```
Debe devolver `4`. Para reiniciar desde cero: `docker compose down -v && docker compose up -d`.

**Si ya tenías la base creada** (los scripts de `db/` solo corren en una base vacía), aplica la migración de usuarios. Es segura de repetir:
```bash
docker exec -i pg-huella psql -U postgres -d huella < db/03_auth.sql
```

Para los factores propios de cada organización (página «Factores de emisión», solo administradores), aplica también:
```bash
docker exec -i pg-huella psql -U postgres -d huella < db/10_factores_organizacion.sql
```

Para mantener el catálogo común de factores (el que comparten todas las organizaciones y la app no deja editar),
instala las funciones de mantenimiento y sigue la guía `docs/catalogo-comun.md`:
```bash
docker exec -i pg-huella psql -U postgres -d huella < db/11_mantenimiento_catalogo.sql
```

Para el logo de la organización (sección «Organización» de «Mi cuenta», solo administradores) aplica esta migración. Es obligatoria:
sin ella falla el ingreso. `./iniciar.sh` ya la aplica en cada arranque.
```bash
docker exec -i pg-huella psql -U postgres -d huella < db/12_logo_organizacion.sql
```

**3. Tests del motor**
```bash
dotnet test
```
Deben pasar los 9 tests.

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

**6. Ingresar**
- **Usuario demo** (solo desarrollo): `demo@local` con contraseña `Demo-huella-2025`. Tiene los datos de ejemplo.
- O pulsa **Crear cuenta**: se crea una organización nueva, vacía, con tu usuario como administrador.

## Usuarios, roles y datos propios
Cada usuario pertenece a una organización y solo ve y modifica los datos de esa organización. Un recurso de otra organización responde como inexistente (404).

| Rol | Puede |
|---|---|
| Administrador | Todo lo del analista y gestionar los usuarios de su organización (menú «Usuarios») |
| Analista | Ver, agregar y editar registros, y calcular el período |
| Revisor | Solo consultar (por ahora igual que el auditor) |
| Auditor | Solo consultar |

- El administrador crea usuarios con una **contraseña temporal**: la persona debe cambiarla en su primer ingreso, antes de ver cualquier dato.
- No hay recuperación por correo: si alguien olvida su contraseña, un administrador la restablece desde «Usuarios».
- Siempre debe quedar al menos un administrador activo.
- Al cambiar la contraseña, el rol o desactivar una cuenta, las sesiones abiertas de esa persona se cierran.
- Cada cambio de usuarios y de registros queda en `log_auditoria` (nunca se guardan contraseñas).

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
Resultado esperado del resumen: Alcance 1 = 3,694 tCO2e, Alcance 2 = 1,750, Alcance 3 = 0,700, total 6,144. Sin la cookie las rutas responden `401`.

## Problemas frecuentes
- **`Connection refused` en el 5432:** Docker Desktop no está abierto o el contenedor no corre (`docker ps`). Si otro proceso usa el puerto (`lsof -i :5432`), cambia `"5432:5432"` por `"5433:5432"` en `docker-compose.yml` y `Port=5433` en `src/HuellaCarbono.Api/appsettings.json`.
- **No puedo ingresar con el usuario demo:** comprueba que la API arrancó en Development (`Usuario demo listo` en el log) y que aplicaste `db/03_auth.sql`. Si ya intentaste varias veces con una clave incorrecta, la cuenta se bloquea 15 minutos.
- **El frontend dice «No se pudo conectar con la API»:** la API no está corriendo en el puerto 5080. Si cambiaste el puerto, actualiza el `proxy` en `web/vite.config.ts`.
- **Error 404/405 en el frontend:** estás ejecutando una versión antigua de la API; reinicia con los archivos de este zip.
- **`vite: command not found`:** falta `npm install` dentro de `web/`.
- **No resuelve el paquete `Npgsql` 10.\*:** en `HuellaCarbono.Api.csproj` cambia `Version="10.*"` por `"9.*"`.
- **Puerto 5080 ocupado:** cambia la URL en `src/HuellaCarbono.Api/Program.cs` (`UseUrls`) y en `web/vite.config.ts`.
- Los registros sin factor aplicable aparecen señalados en el panel y en `sinFactor` de la respuesta de `/calcular`.

## Estructura
- `db/` esquema, datos de ejemplo y migración de usuarios
- `src/HuellaCarbono.Motor` motor de cálculo (sin dependencias)
- `src/HuellaCarbono.Api` API (Npgsql directo, sin ORM): `Seguridad/` (contraseñas, validaciones, sesión), `Datos/`, `Endpoints/`
- `tests/HuellaCarbono.Motor.Tests` tests xunit del motor
- `web/` frontend (Vite + React + TypeScript)
- `docs/api.md` diseño completo de la API (lo implementado es un subconjunto)

## App móvil
En `mobile/` está la app para iOS y Android (Expo) para el trabajo de terreno: consultar el inventario y
registrar actividad. Cómo ejecutarla: `mobile/README.md`.

