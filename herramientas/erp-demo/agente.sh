#!/usr/bin/env bash
# Agente de sincronización de erp_demo: se deja corriendo y responde al botón «Sincronizar» de «Conexiones».
# Cada INTERVALO segundos pregunta a Huella si hay una solicitud; si la hay, ejecuta enviar.sh (facturas
# pendientes + inventario) y avisa cómo terminó. No abre puertos: es la herramienta la que consulta a Huella,
# así que sirve detrás de un firewall. Spec: SPEC-estado-conexiones.md
# Uso: HUELLA_LLAVE=hc_… [HUELLA_URL=http://localhost:5080] [INTERVALO=5] herramientas/erp-demo/agente.sh
# Se detiene con Ctrl+C.
set -u -o pipefail
: "${HUELLA_LLAVE:?Define HUELLA_LLAVE con la llave de la conexión (página «Conexiones»).}"
URL="${HUELLA_URL:-http://localhost:5080}"
URL="${URL%/}"
BASE="${URL%/entrada}/entrada"
INTERVALO="${INTERVALO:-5}"
DIR="$(cd "$(dirname "$0")" && pwd)"

temporal=$(mktemp -d)
trap 'rm -rf "$temporal"' EXIT
trap 'echo; echo "Agente detenido."; exit 0' INT TERM

ahora() { date '+%H:%M:%S'; }

# Texto → cadena JSON (comillas, barras y saltos de línea).
json_texto() { printf '%s' "$1" | sed -e 's/\\/\\\\/g' -e 's/"/\\"/g' | awk 'NR > 1 { printf " · " } { printf "%s", $0 }'; }

echo "Agente de erp_demo consultando $BASE cada $INTERVALO s. Ctrl+C para detener."
ultimo_error=""
while true; do
  : > "$temporal/solicitud.json"
  codigo=$(curl -sS -o "$temporal/solicitud.json" -w '%{http_code}' -X POST \
    -H "Authorization: Bearer $HUELLA_LLAVE" "$BASE/solicitud/tomar" 2>"$temporal/curl.err") || codigo=000

  case "$codigo" in
    204) ultimo_error="" ;;
    200)
      ultimo_error=""
      id=$(sed -n 's/^{"id":\([0-9]*\).*/\1/p' "$temporal/solicitud.json")
      quien=$(sed -n 's/.*"solicitadaPor":"\([^"]*\)".*/\1/p' "$temporal/solicitud.json")
      echo "[$(ahora)] Solicitud $id de $quien: sincronizando…"
      if salida=$("$DIR/enviar.sh" 2>&1); then estado=completada; else estado=fallida; fi
      # Al panel van las dos líneas de resumen (facturas enviadas e inventario), no el detalle por factura.
      resumen=$(grep -E "enviadas,|Inventario informado|No se pudo" <<<"$salida" || tail -n 2 <<<"$salida")
      printf '%s\n' "$salida" | sed 's/^/    /'
      fin=$(curl -sS -o /dev/null -w '%{http_code}' -X POST -H "Authorization: Bearer $HUELLA_LLAVE" \
        -H "Content-Type: application/json" \
        -d "{\"estado\":\"$estado\",\"mensaje\":\"$(json_texto "$resumen")\"}" "$BASE/solicitud/$id/terminar") || fin=000
      echo "[$(ahora)] Solicitud $id $estado (Huella respondió $fin)."
      continue ;;   # puede haber otra esperando: se consulta de inmediato
    *)
      # Se avisa una vez por tipo de error para no llenar la pantalla mientras la API está caída.
      error="$codigo $(tr -d '\n' < "$temporal/solicitud.json" 2>/dev/null)$(tr -d '\n' < "$temporal/curl.err")"
      if [[ "$error" != "$ultimo_error" ]]; then
        echo "[$(ahora)] No se pudo consultar a Huella → $error" >&2
        ultimo_error="$error"
      fi
      [[ "$codigo" == 401 ]] && { echo "La llave no es válida: revisa HUELLA_LLAVE." >&2; exit 1; } ;;
  esac
  sleep "$INTERVALO"
done
