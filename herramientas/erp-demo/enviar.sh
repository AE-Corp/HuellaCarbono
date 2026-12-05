#!/usr/bin/env bash
# Envía a Huella Carbono las facturas pendientes de erp_demo (nuevas o modificadas desde el último envío) y las
# marca como enviadas. Es el ejemplo de «la conexión más simple posible» para un sistema con base de datos:
# una consulta, un POST por factura con la llave y una marca de envío. Al final informa el inventario completo
# (clave y SHA-256 de cada factura) para que «Conexiones» muestre el estado de sincronización.
# Specs: SPEC-recepcion-facturas.md, SPEC-estado-conexiones.md
# Uso: HUELLA_LLAVE=hc_… [HUELLA_URL=http://localhost:5080] [SOLO_INVENTARIO=1] herramientas/erp-demo/enviar.sh
#      SOLO_INVENTARIO=1: no envía facturas, solo informa el inventario (para ver diferencias en «Conexiones»).
set -eu -o pipefail
: "${HUELLA_LLAVE:?Define HUELLA_LLAVE con la llave de la conexión (página «Conexiones»).}"
URL="${HUELLA_URL:-http://localhost:5080}"
URL="${URL%/}"
BASE="${URL%/entrada}/entrada"
URL="$BASE/facturas"

psql_erp() { docker exec -i pg-huella psql -U postgres -d erp_demo -v ON_ERROR_STOP=1 -tA "$@"; }

temporal=$(mktemp -d)
trap 'rm -rf "$temporal"' EXIT

enviadas=0; fallidas=0
if [[ "${SOLO_INVENTARIO:-0}" != 1 ]]; then
# encode(…, 'base64') corta en líneas de 76 caracteres: la consulta quita esos saltos.
while read -r id nombre contenido; do
  printf '%s' "$contenido" | base64 -d > "$temporal/factura.xml"
  codigo=$(curl -sS -o "$temporal/respuesta.json" -w '%{http_code}' \
    -H "Authorization: Bearer $HUELLA_LLAVE" -H "Content-Type: application/xml" -H "X-Archivo: $nombre.xml" \
    --data-binary @"$temporal/factura.xml" "$URL") || codigo=000
  respuesta=$(tr -d '\n' < "$temporal/respuesta.json" 2>/dev/null || true)
  entrega=$(sed -n 's/.*"entregaId":\([0-9]*\).*/\1/p' <<<"$respuesta")
  estado=$(sed -n 's/^{"entregaId":[0-9]*,"estado":"\([a-z_]*\)".*/\1/p' <<<"$respuesta")

  case "$codigo" in
    201|422)
      # (< /dev/null: docker exec -i leería el resto de la lista de facturas.)
      # Recibida o rechazada, la factura quedó registrada en Huella Carbono: no se reenvía hasta que cambie.
      psql_erp -q -c "update factura set enviada_en = now(), respuesta_envio = '$codigo entrega $entrega $estado' where id = $id" < /dev/null
      echo "$nombre → $codigo entrega $entrega ($estado)"
      enviadas=$((enviadas + 1)) ;;
    *)
      echo "$nombre → $codigo $respuesta" >&2
      fallidas=$((fallidas + 1))
      # Llave inválida o límite de peticiones: no tiene sentido seguir.
      [[ "$codigo" == 401 || "$codigo" == 429 ]] && break ;;
  esac
done < <(psql_erp -F ' ' -c \
  "select id, rut_emisor || '_' || tipo_dte || '_' || folio, replace(encode(xml, 'base64'), E'\\n', '') from factura_pendiente")
echo "$enviadas enviadas, $fallidas con error."
fi

# Inventario: todo lo que tiene la fuente (no solo lo pendiente). El hash es el de los bytes que se envían,
# así Huella distingue una factura que cambió y no se reenvió.
psql_erp -c "select json_build_object('documentos', coalesce(json_agg(json_build_object(
    'clave', rut_emisor || '/' || tipo_dte || '/' || folio, 'hash', encode(sha256(xml), 'hex')) order by id), '[]'))
  from factura" > "$temporal/inventario.json"
codigo=$(curl -sS -o "$temporal/respuesta.json" -w '%{http_code}' \
  -H "Authorization: Bearer $HUELLA_LLAVE" -H "Content-Type: application/json" \
  --data-binary @"$temporal/inventario.json" "$BASE/inventario") || codigo=000
respuesta=$(tr -d '\n' < "$temporal/respuesta.json" 2>/dev/null || true)
if [[ "$codigo" == 200 ]]; then
  resumen=${respuesta%%\"diferencias\"*}   # sin la lista: sus elementos también traen "estado"
  campo() { sed -n "s/.*\"$1\":\([0-9a-z_\"]*\).*/\1/p" <<<"$resumen" | tr -d '"'; }
  echo "Inventario informado: $(campo estado) — $(campo alDia) de $(campo enFuente) al día," \
    "$(campo faltan) faltan, $(campo desactualizadas) cambiaron, $(campo rechazadas) rechazadas."
else
  echo "No se pudo informar el inventario → $codigo $respuesta" >&2
  fallidas=$((fallidas + 1))
fi

[[ $fallidas -eq 0 ]]
