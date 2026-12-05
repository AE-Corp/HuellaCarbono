"""Genera erp_demo.sql: la base de un ERP ficticio con facturas electrónicas (DTE del SII) de 2025 recibidas por
«Demo SpA» (la organización del usuario demo). Sirve para probar las conexiones y, cuando existan, el envío
automático de facturas (MAPA-facturas-automaticas.md).

Todo es ficticio: RUT con dígito verificador válido pero inventados, empresas y direcciones inventadas.

Uso (desde la raíz del repo):
    python3 herramientas/erp-demo/generar.py > herramientas/erp-demo/erp_demo.sql
"""
import calendar
import random
from datetime import date, timedelta
from decimal import Decimal, ROUND_HALF_UP


def dv(n: int) -> str:
    s, f = 0, 2
    while n:
        s += n % 10 * f
        f = 2 if f == 7 else f + 1
        n //= 10
    r = 11 - s % 11
    return "0" if r == 11 else "K" if r == 10 else str(r)


def rut(n: int) -> str:
    return f"{n}-{dv(n)}"


RECEPTOR = {"rut": "77222222-K", "razon": "Demo SpA", "giro": "Manufactura", "dir": "Camino a Ñipas km 4", "comuna": "Ránquil"}

PROVEEDORES = [
    # rut, razón social, giro, servicio, unidad DTE, ítem, precio unitario aprox.
    (rut(76111111), "Distribuidora Eléctrica Ñuble Demo S.A.", "Distribución de energía eléctrica", "electricidad", "KWH", "Consumo energía activa", 145),
    (rut(76333333), "Combustibles del Sur Demo Ltda.", "Venta de combustibles", "diesel", "LTS", "Petróleo diésel", 1012),
    (rut(76444444), "Estaciones Demo SpA", "Venta de combustibles", "gasolina", "Litros", "Gasolina 93", 1290),
    (rut(96555555), "Gas Natural Demo S.A.", "Distribución de gas", "gas", "M3", "Gas natural (GNV)", 690),
]

# Servicios contratados por Demo SpA: N.º de cliente que el proveedor pone en CdgIntRecep → instalación.
SERVICIOS = [
    ("CLI-0045871", 0, "Planta Norte", (9000, 14000)),
    ("CLI-0045872", 0, "test instalacion", (1500, 3000)),
    ("FLOTA-118", 1, "Planta Norte", (800, 1600)),
    ("TARJ-5521", 2, "Planta Norte", (150, 400)),
    ("GN-77031", 3, "test instalacion", (300, 900)),
]

random.seed(2025)
dinero = lambda x: int(Decimal(x).quantize(Decimal("1"), rounding=ROUND_HALF_UP))


def xml_dte(tipo, folio, emision, desde, hasta, prov, n_cliente, item, cantidad, unidad, precio, referencia=None):
    rut_e, razon, giro = prov[0], prov[1], prov[2]
    neto = dinero(Decimal(str(cantidad)) * precio)
    iva = dinero(neto * Decimal("0.19"))
    periodo = f"<PeriodoDesde>{desde}</PeriodoDesde><PeriodoHasta>{hasta}</PeriodoHasta>" if desde else ""
    ref = ""
    if referencia:
        ref = (f"<Referencia><NroLinRef>1</NroLinRef><TpoDocRef>{referencia[0]}</TpoDocRef><FolioRef>{referencia[1]}</FolioRef>"
               f"<FchRef>{referencia[2]}</FchRef><CodRef>3</CodRef><RazonRef>{referencia[3]}</RazonRef></Referencia>")
    xml = f"""<?xml version="1.0" encoding="ISO-8859-1"?>
<DTE version="1.0" xmlns="http://www.sii.cl/SiiDte">
  <Documento ID="F{folio}T{tipo}">
    <Encabezado>
      <IdDoc><TipoDTE>{tipo}</TipoDTE><Folio>{folio}</Folio><FchEmis>{emision}</FchEmis>{periodo}</IdDoc>
      <Emisor><RUTEmisor>{rut_e}</RUTEmisor><RznSoc>{razon}</RznSoc><GiroEmis>{giro}</GiroEmis></Emisor>
      <Receptor><RUTRecep>{RECEPTOR['rut']}</RUTRecep><CdgIntRecep>{n_cliente}</CdgIntRecep><RznSocRecep>{RECEPTOR['razon']}</RznSocRecep><GiroRecep>{RECEPTOR['giro']}</GiroRecep><DirRecep>{RECEPTOR['dir']}</DirRecep><CmnaRecep>{RECEPTOR['comuna']}</CmnaRecep></Receptor>
      <Totales><MntNeto>{neto}</MntNeto><TasaIVA>19</TasaIVA><IVA>{iva}</IVA><MntTotal>{neto + iva}</MntTotal></Totales>
    </Encabezado>
    <Detalle><NroLinDet>1</NroLinDet><NmbItem>{item}</NmbItem><QtyItem>{cantidad}</QtyItem><UnmdItem>{unidad}</UnmdItem><PrcItem>{precio}</PrcItem><MontoItem>{neto}</MontoItem></Detalle>
    {ref}
  </Documento>
</DTE>"""
    return xml, neto, iva


def sql_texto(s):
    return "'" + s.replace("'", "''") + "'"


filas = []
folios = {p[0]: 1000 * (i + 1) for i, p in enumerate(PROVEEDORES)}
for mes in range(1, 13):
    desde = date(2025, mes, 1)
    hasta = date(2025, mes, calendar.monthrange(2025, mes)[1])
    emision = hasta + timedelta(days=5)
    for n_cliente, iprov, _, (minimo, maximo) in SERVICIOS:
        prov = PROVEEDORES[iprov]
        folios[prov[0]] += 1
        decimales = 1 if prov[4] == "KWH" else 3 if prov[4] in ("LTS", "Litros") else 0
        cantidad = round(random.uniform(minimo, maximo), decimales)
        con_periodo = prov[3] in ("electricidad", "gas")
        filas.append(dict(tipo=33, folio=folios[prov[0]], emision=emision, desde=desde if con_periodo else None,
                          hasta=hasta if con_periodo else None, prov=prov, n_cliente=n_cliente, cantidad=cantidad))

# Una nota de crédito: corrige la lectura de la factura de electricidad de marzo de Planta Norte.
marzo = next(f for f in filas if f["prov"][3] == "electricidad" and f["n_cliente"] == "CLI-0045871" and f["desde"].month == 3)
folios[marzo["prov"][0]] += 1
filas.append(dict(tipo=61, folio=folios[marzo["prov"][0]], emision=marzo["emision"] + timedelta(days=10), desde=None, hasta=None,
                  prov=marzo["prov"], n_cliente="CLI-0045871", cantidad=round(marzo["cantidad"] * 0.05, 1),
                  referencia=(33, marzo["folio"], marzo["emision"], "Corrige lectura de medidor")))

print("""-- Base de un ERP ficticio con facturas electrónicas recibidas por Demo SpA en 2025.
-- Generado por herramientas/erp-demo/generar.py: no editar a mano. Todos los datos son ficticios.
-- Se recrea con herramientas/erp-demo/crear.sh (borra y vuelve a crear la base erp_demo).

CREATE TABLE proveedor (
    rut          TEXT PRIMARY KEY,
    razon_social TEXT NOT NULL,
    giro         TEXT NOT NULL,
    servicio     TEXT NOT NULL            -- electricidad, diesel, gasolina, gas
);

-- Servicios contratados: el N.º de cliente que el proveedor informa en el DTE (CdgIntRecep) y la instalación
-- de Huella Carbono a la que corresponde (lo que luego definirán las reglas de asignación).
CREATE TABLE servicio_contratado (
    n_cliente     TEXT PRIMARY KEY,
    proveedor_rut TEXT NOT NULL REFERENCES proveedor(rut),
    instalacion   TEXT NOT NULL
);

CREATE TABLE factura (
    id              BIGSERIAL PRIMARY KEY,
    rut_emisor      TEXT NOT NULL REFERENCES proveedor(rut),
    tipo_dte        SMALLINT NOT NULL,     -- 33 factura electrónica, 61 nota de crédito
    folio           BIGINT NOT NULL,
    fecha_emision   DATE NOT NULL,
    periodo_desde   DATE,
    periodo_hasta   DATE,
    n_cliente       TEXT REFERENCES servicio_contratado(n_cliente),
    item            TEXT NOT NULL,
    cantidad        NUMERIC(18,3) NOT NULL,
    unidad          TEXT NOT NULL,
    monto_neto      BIGINT NOT NULL,
    iva             BIGINT NOT NULL,
    monto_total     BIGINT NOT NULL,
    xml             BYTEA NOT NULL,        -- el DTE tal como lo entrega el SII (ISO-8859-1)
    creada_en       TIMESTAMPTZ NOT NULL DEFAULT now(),
    actualizada_en  TIMESTAMPTZ NOT NULL DEFAULT now(),
    -- Control de envío a Huella Carbono: null = pendiente de enviar.
    enviada_en      TIMESTAMPTZ,
    respuesta_envio TEXT,
    UNIQUE (rut_emisor, tipo_dte, folio)
);

-- Al modificar una factura queda pendiente de reenviar (simula «se actualizó la factura»).
CREATE FUNCTION marcar_actualizada() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF (NEW.xml, NEW.cantidad, NEW.monto_total) IS DISTINCT FROM (OLD.xml, OLD.cantidad, OLD.monto_total) THEN
        NEW.actualizada_en := now();
        NEW.enviada_en := NULL;
        NEW.respuesta_envio := NULL;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER factura_actualizada BEFORE UPDATE ON factura FOR EACH ROW EXECUTE FUNCTION marcar_actualizada();

-- Lo que una integración enviaría: facturas nuevas o actualizadas desde el último envío.
CREATE VIEW factura_pendiente AS
    SELECT * FROM factura WHERE enviada_en IS NULL ORDER BY fecha_emision, id;

-- El XML como texto, para leerlo en DBeaver.
CREATE VIEW factura_xml AS
    SELECT id, rut_emisor, tipo_dte, folio, convert_from(xml, 'LATIN1') AS xml_texto FROM factura;

-- Para la conexión «Huella lee la base» (SPEC-conexion-lectura.md): la vista con las columnas que espera Huella y
-- un usuario que solo puede leerla. Contraseña de desarrollo; el rol es del servidor, así que puede existir ya.
CREATE VIEW huella_facturas AS
    SELECT rut_emisor, tipo_dte, folio, xml, actualizada_en FROM factura;
DO $$ BEGIN
    CREATE ROLE huella_lector LOGIN PASSWORD 'lector-dev';
EXCEPTION WHEN duplicate_object THEN NULL; END $$;
GRANT CONNECT ON DATABASE erp_demo TO huella_lector;
GRANT USAGE ON SCHEMA public TO huella_lector;
GRANT SELECT ON huella_facturas TO huella_lector;
""")

print("INSERT INTO proveedor (rut, razon_social, giro, servicio) VALUES")
print(",\n".join(f"    ({sql_texto(p[0])}, {sql_texto(p[1])}, {sql_texto(p[2])}, {sql_texto(p[3])})" for p in PROVEEDORES) + ";\n")

print("INSERT INTO servicio_contratado (n_cliente, proveedor_rut, instalacion) VALUES")
print(",\n".join(f"    ({sql_texto(n)}, {sql_texto(PROVEEDORES[i][0])}, {sql_texto(inst)})" for n, i, inst, _ in SERVICIOS) + ";\n")

print("INSERT INTO factura (rut_emisor, tipo_dte, folio, fecha_emision, periodo_desde, periodo_hasta, n_cliente, item,\n"
      "                     cantidad, unidad, monto_neto, iva, monto_total, xml) VALUES")
valores = []
for f in filas:
    p = f["prov"]
    item = ("Ajuste " + p[5][0].lower() + p[5][1:]) if f["tipo"] == 61 else p[5]
    x, neto, iva = xml_dte(f["tipo"], f["folio"], f["emision"], f["desde"], f["hasta"], p, f["n_cliente"], item,
                           f["cantidad"], p[4], p[6], f.get("referencia"))
    nulo = lambda d: f"'{d}'" if d else "NULL"
    valores.append(
        f"    ({sql_texto(p[0])}, {f['tipo']}, {f['folio']}, '{f['emision']}', {nulo(f['desde'])}, {nulo(f['hasta'])}, "
        f"{sql_texto(f['n_cliente'])}, {sql_texto(item)}, {f['cantidad']}, {sql_texto(p[4])}, {neto}, {iva}, {neto + iva},\n"
        f"     convert_to({sql_texto(x)}, 'LATIN1'))")
print(",\n".join(valores) + ";")
