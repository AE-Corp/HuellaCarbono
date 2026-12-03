#!/usr/bin/env bash
# Crea (o recrea desde cero) la base erp_demo: un ERP ficticio con facturas electrónicas de Demo SpA, en el
# mismo PostgreSQL de desarrollo (contenedor pg-huella). No toca la base huella.
# Uso: herramientas/erp-demo/crear.sh
set -eu -o pipefail
cd "$(dirname "$0")"

python3 generar.py > erp_demo.sql
docker exec pg-huella psql -U postgres -qc "drop database if exists erp_demo with (force)"
docker exec pg-huella psql -U postgres -qc "create database erp_demo"
docker exec -i pg-huella psql -U postgres -d erp_demo -q -v ON_ERROR_STOP=1 < erp_demo.sql
docker exec pg-huella psql -U postgres -d erp_demo -c \
  "select p.servicio, f.tipo_dte, count(*) as facturas, sum(f.cantidad) as cantidad, f.unidad
   from factura f join proveedor p on p.rut = f.rut_emisor group by 1, 2, 5 order by 1, 2"
