#!/usr/bin/env bash
# Exporta el XML de cada factura de erp_demo a herramientas/erp-demo/xml/<rut>_<tipo>_<folio>.xml (bytes
# originales, ISO-8859-1), para subirlos en «Reglas de facturas» → «Probar con una factura».
# Uso: herramientas/erp-demo/exportar_xml.sh
set -eu -o pipefail
cd "$(dirname "$0")"
rm -rf xml && mkdir -p xml
docker exec pg-huella psql -U postgres -d erp_demo -tA -F ' ' \
  -c "select rut_emisor || '_' || tipo_dte || '_' || folio, replace(encode(xml, 'base64'), E'\\n', '') from factura order by id" |
while read -r nombre contenido; do
  # encode(…, 'base64') corta en líneas de 76 caracteres: la consulta quita esos saltos.
  printf '%s' "$contenido" | base64 -d > "xml/$nombre.xml"
done
echo "$(ls xml | wc -l | tr -d ' ') archivos en herramientas/erp-demo/xml/"
