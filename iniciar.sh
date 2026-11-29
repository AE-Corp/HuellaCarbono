#!/usr/bin/env bash
# Inicia todos los servicios del proyecto con un comando: base de datos (Docker), API (.NET) y frontend (Vite).
# Uso: ./iniciar.sh [--detener-bd] [--ayuda]
# Se detiene con Ctrl+C. Compatible con el bash 3.2 que trae macOS.

# shellcheck disable=SC2317  # varias funciones se invocan desde 'trap'
set -eu -o pipefail

# Todo se ejecuta desde la carpeta donde está este script (la raíz del proyecto)
cd "$(dirname "$0")"

CONTENEDOR="pg-huella"
PUERTO_BD=5432
PUERTO_API=5080
PUERTO_WEB=5173
DETENER_BD=0
PID_API=""
PID_WEB=""
COMPOSE=""

ayuda() {
  cat <<'EOF'
Uso: ./iniciar.sh [opciones]

Inicia la base de datos (Docker), la API (.NET) y el frontend (Vite).
Con Ctrl+C se detienen la API y el frontend; la base de datos sigue corriendo.

Opciones:
  --detener-bd   Al salir, detiene también el contenedor de la base de datos
  --ayuda        Muestra esta ayuda

Registros: logs/api.log y logs/web.log
EOF
}

for arg in "$@"; do
  case "$arg" in
    --detener-bd) DETENER_BD=1 ;;
    -h|--ayuda) ayuda; exit 0 ;;
    *) echo "Opción desconocida: $arg" >&2; ayuda >&2; exit 1 ;;
  esac
done

# Colores solo si la salida es una terminal
if [ -t 1 ]; then
  VERDE=$'\033[32m'; ROJO=$'\033[31m'; AMARILLO=$'\033[33m'; NEGRITA=$'\033[1m'; FIN=$'\033[0m'
else
  VERDE=""; ROJO=""; AMARILLO=""; NEGRITA=""; FIN=""
fi

paso() { echo "${NEGRITA}==>${FIN} $*"; }
ok()   { echo "    ${VERDE}ok${FIN} $*"; }
aviso() { echo "    ${AMARILLO}aviso${FIN} $*"; }
fallar() { echo "${ROJO}error:${FIN} $*" >&2; exit 1; }

# --- Detención de procesos ---------------------------------------------------

# Imprime el pid indicado y el de todos sus descendientes
descendientes() {
  local pid=$1 hijo
  echo "$pid"
  for hijo in $(pgrep -P "$pid" 2>/dev/null || true); do
    descendientes "$hijo"
  done
}

# Detiene un proceso y sus hijos: primero con TERM y, si siguen vivos tras 5 s, con KILL
detener_arbol() {
  local pids p vivos
  pids=$(descendientes "$1")
  # Sin comillas a propósito: $pids es una lista de PIDs separada por espacios
  # shellcheck disable=SC2086
  kill $pids 2>/dev/null || true
  for _ in 1 2 3 4 5; do
    vivos=0
    for p in $pids; do
      if kill -0 "$p" 2>/dev/null; then vivos=1; fi
    done
    if [ "$vivos" = 0 ]; then return 0; fi
    sleep 1
  done
  # shellcheck disable=SC2086
  kill -9 $pids 2>/dev/null || true
}

# Se ejecuta siempre al salir (Ctrl+C, error o fin normal)
limpiar() {
  local codigo=$?
  trap - EXIT INT TERM
  if [ -n "$PID_WEB" ] || [ -n "$PID_API" ]; then
    echo
    paso "Deteniendo servicios"
  fi
  if [ -n "$PID_WEB" ]; then detener_arbol "$PID_WEB"; ok "frontend detenido"; fi
  if [ -n "$PID_API" ]; then detener_arbol "$PID_API"; ok "API detenida"; fi
  if [ "$DETENER_BD" = 1 ] && [ -n "$COMPOSE" ]; then
    if $COMPOSE stop db >/dev/null 2>&1; then
      ok "base de datos detenida"
    else
      aviso "no se pudo detener la base de datos"
    fi
  fi
  exit "$codigo"
}
trap limpiar EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

# --- Utilidades ---------------------------------------------------------------

puerto_ocupado() {
  command -v lsof >/dev/null 2>&1 && lsof -nP -iTCP:"$1" -sTCP:LISTEN -t >/dev/null 2>&1
}

# Espera hasta que la URL responda; si el proceso indicado muere antes, devuelve error
esperar_url() {
  local url=$1 pid=$2 segundos=$3
  for _ in $(seq 1 "$segundos"); do
    if curl -fsS -o /dev/null "$url" 2>/dev/null; then return 0; fi
    if ! kill -0 "$pid" 2>/dev/null; then return 2; fi
    sleep 1
  done
  return 1
}

psql_bd() {
  docker exec -i "$CONTENEDOR" psql -U postgres -d huella -v ON_ERROR_STOP=1 -q "$@"
}

mostrar_log() {
  echo "--- últimas líneas de $1 ---" >&2
  tail -n 25 "$1" >&2 || true
  echo "-----------------------------" >&2
}

# --- 1. Requisitos ------------------------------------------------------------

paso "Comprobando requisitos"

command -v docker >/dev/null 2>&1 || fallar "no se encontró Docker. Instala Docker Desktop y vuelve a ejecutar."
docker info >/dev/null 2>&1 || fallar "Docker no está corriendo. Abre Docker Desktop, espera a que termine de iniciar y vuelve a ejecutar."
if docker compose version >/dev/null 2>&1; then
  COMPOSE="docker compose"
elif command -v docker-compose >/dev/null 2>&1; then
  COMPOSE="docker-compose"
else
  fallar "no se encontró 'docker compose'. Actualiza Docker Desktop."
fi

command -v dotnet >/dev/null 2>&1 || fallar "no se encontró .NET. Instálalo con: brew install --cask dotnet-sdk"
DOTNET_MAYOR=$(dotnet --version | cut -d. -f1)
[ "$DOTNET_MAYOR" -ge 10 ] 2>/dev/null || fallar "se necesita el SDK de .NET 10 o superior (tienes $(dotnet --version))."

command -v node >/dev/null 2>&1 || fallar "no se encontró Node.js. Instálalo con: brew install node"
command -v npm >/dev/null 2>&1 || fallar "no se encontró npm. Reinstala Node.js: brew install node"
NODE_MAYOR=$(node --version | sed 's/^v//' | cut -d. -f1)
[ "$NODE_MAYOR" -ge 20 ] 2>/dev/null || fallar "se necesita Node.js 20 o superior (tienes $(node --version))."

[ -f docker-compose.yml ] || fallar "no se encontró docker-compose.yml. Ejecuta este script desde la raíz del proyecto."
[ -d src/HuellaCarbono.Api ] || fallar "no se encontró src/HuellaCarbono.Api."
[ -d web ] || fallar "no se encontró la carpeta web/."
ok "Docker, .NET $(dotnet --version) y Node $(node --version)"

# Puertos de la API y del frontend: si están ocupados, lo más probable es una ejecución anterior
if puerto_ocupado "$PUERTO_API"; then
  fallar "el puerto $PUERTO_API ya está en uso (¿una ejecución anterior de la API?). Revisa con: lsof -i :$PUERTO_API"
fi
if puerto_ocupado "$PUERTO_WEB"; then
  fallar "el puerto $PUERTO_WEB ya está en uso (¿una ejecución anterior del frontend?). Revisa con: lsof -i :$PUERTO_WEB"
fi

# --- 2. Base de datos ---------------------------------------------------------

paso "Iniciando la base de datos"

EN_MARCHA=$(docker ps --filter "name=^${CONTENEDOR}\$" --filter "status=running" -q)
EXISTE=$(docker ps -a --filter "name=^${CONTENEDOR}\$" -q)

# Un contenedor con ese nombre que no viene de docker compose (creado a mano) impide usar el compose
if [ -n "$EXISTE" ]; then
  PROYECTO=$(docker inspect -f '{{index .Config.Labels "com.docker.compose.project"}}' "$CONTENEDOR" 2>/dev/null || true)
  if [ -z "$PROYECTO" ]; then
    fallar "ya existe un contenedor '$CONTENEDOR' creado a mano. Elimínalo con 'docker rm -f $CONTENEDOR' (sus datos están en un volumen aparte) y vuelve a ejecutar."
  fi
fi

if [ -z "$EN_MARCHA" ] && puerto_ocupado "$PUERTO_BD"; then
  fallar "el puerto $PUERTO_BD ya está en uso por otro programa (por ejemplo un PostgreSQL local). Revisa con: lsof -i :$PUERTO_BD"
fi

$COMPOSE up -d db >/dev/null 2>&1 || fallar "no se pudo iniciar la base de datos. Revisa con: $COMPOSE logs db"

BD_LISTA=0
for _ in $(seq 1 60); do
  # Se consulta por TCP: durante la inicialización el servidor temporal solo escucha en socket local
  if docker exec "$CONTENEDOR" pg_isready -h 127.0.0.1 -U postgres -d huella >/dev/null 2>&1; then
    BD_LISTA=1
    break
  fi
  sleep 1
done
[ "$BD_LISTA" = 1 ] || fallar "la base de datos no respondió en 60 s. Revisa con: $COMPOSE logs db"
ok "PostgreSQL listo en el puerto $PUERTO_BD"

# Si la base está vacía se carga el esquema y los datos de ejemplo; la migración de usuarios se aplica
# siempre (es idempotente) para bases creadas antes de existir el login.
TIENE_ESQUEMA=$(psql_bd -tA -c "select to_regclass('public.registro_actividad') is not null" | tr -d '[:space:]') \
  || fallar "no se pudo consultar la base de datos. Revisa con: $COMPOSE logs db"
if [ "$TIENE_ESQUEMA" != "t" ]; then
  aviso "la base está vacía: cargando esquema y datos de ejemplo"
  psql_bd < db/01_schema.sql
  psql_bd < db/02_seed.sql
fi
psql_bd < db/03_auth.sql
ok "esquema y usuarios al día"

# --- 3. Dependencias del frontend -----------------------------------------------

if [ ! -d web/node_modules ]; then
  paso "Instalando dependencias del frontend (solo la primera vez)"
  (cd web && npm install --no-audit --no-fund) || fallar "falló 'npm install' en web/."
fi

# --- 4. API -----------------------------------------------------------------------

mkdir -p logs
: > logs/api.log
: > logs/web.log

paso "Iniciando la API (la primera vez compila y puede tardar)"
ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/HuellaCarbono.Api --no-launch-profile > logs/api.log 2>&1 &
PID_API=$!

if esperar_url "http://localhost:$PUERTO_API/salud" "$PID_API" 180; then
  ok "API lista en http://localhost:$PUERTO_API"
else
  mostrar_log logs/api.log
  fallar "la API no arrancó. El detalle está en logs/api.log."
fi

# --- 5. Frontend ------------------------------------------------------------------

paso "Iniciando el frontend"
(cd web && exec npm run dev -- --strictPort) > logs/web.log 2>&1 &
PID_WEB=$!

if esperar_url "http://localhost:$PUERTO_WEB" "$PID_WEB" 60; then
  ok "frontend listo en http://localhost:$PUERTO_WEB"
else
  mostrar_log logs/web.log
  fallar "el frontend no arrancó. El detalle está en logs/web.log."
fi

# --- 6. Todo listo ------------------------------------------------------------------

echo
echo "${NEGRITA}Todo listo.${FIN}"
echo "  Aplicación:  http://localhost:$PUERTO_WEB"
echo "  API:         http://localhost:$PUERTO_API/salud"
echo "  Usuario demo (solo desarrollo): demo@local / Demo-huella-2025"
echo "  Registros:   tail -f logs/api.log   |   tail -f logs/web.log"
echo
echo "Presiona Ctrl+C para detener la API y el frontend."

# Se queda esperando; si uno de los dos servicios se cae, lo avisa y sale
while kill -0 "$PID_API" 2>/dev/null && kill -0 "$PID_WEB" 2>/dev/null; do
  sleep 1
done

if ! kill -0 "$PID_API" 2>/dev/null; then
  mostrar_log logs/api.log
  fallar "la API se detuvo inesperadamente."
fi
mostrar_log logs/web.log
fallar "el frontend se detuvo inesperadamente."
