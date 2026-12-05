# Genera las muestras sintéticas de DTE (RUT y empresas ficticios) que usan las pruebas de LectorDte.
# Uso (desde la raíz del repo): python3 tests/HuellaCarbono.Api.Tests/Herramientas/generar_muestras_dte.py tests/HuellaCarbono.Api.Tests/Muestras/dte
import sys,os
M=sys.argv[1]
def w(nombre, texto, enc="ISO-8859-1"):
    open(os.path.join(M,nombre),'wb').write(texto.encode(enc))

firma = '''<Signature xmlns="http://www.w3.org/2000/09/xmldsig#"><SignedInfo><CanonicalizationMethod Algorithm="http://www.w3.org/TR/2001/REC-xml-c14n-20010315"/><SignatureMethod Algorithm="http://www.w3.org/2000/09/xmldsig#rsa-sha1"/><Reference URI="#{id}"><DigestValue>QUJDREVGR0g=</DigestValue></Reference></SignedInfo><SignatureValue>ZmlybWEtZGUtcHJ1ZWJh</SignatureValue></Signature>'''

def dte(id, tipo, folio, items, extra_iddoc="", totales='<MntNeto>100000</MntNeto><TasaIVA>19</TasaIVA><IVA>19000</IVA><MntTotal>119000</MntTotal>', referencias="", ns=True, rut_emisor="76111111-6", razon="Distribuidora Eléctrica Ñuble Demo S.A."):
    xmlns = ' xmlns="http://www.sii.cl/SiiDte"' if ns else ''
    return f'''<DTE version="1.0"{xmlns}>
  <Documento ID="{id}">
    <Encabezado>
      <IdDoc><TipoDTE>{tipo}</TipoDTE><Folio>{folio}</Folio><FchEmis>2026-02-05</FchEmis>{extra_iddoc}</IdDoc>
      <Emisor><RUTEmisor>{rut_emisor}</RUTEmisor><RznSoc>{razon}</RznSoc><GiroEmis>Distribución de energía eléctrica</GiroEmis><Acteco>351020</Acteco><DirOrigen>Av. Libertad 1234</DirOrigen><CmnaOrigen>Chillán</CmnaOrigen></Emisor>
      <Receptor><RUTRecep>77.222.222-k</RUTRecep><CdgIntRecep>CLI-0045871</CdgIntRecep><RznSocRecep>Compañía Demo SpA</RznSocRecep><GiroRecep>Manufactura</GiroRecep><DirRecep>Camino a Ñipas km 4</DirRecep><CmnaRecep>Ránquil</CmnaRecep></Receptor>
      <Totales>{totales}</Totales>
    </Encabezado>
{items}{referencias}
    <TED version="1.0"><DD><RE>{rut_emisor}</RE><TD>{tipo}</TD><F>{folio}</F></DD><FRMT algoritmo="SHA1withRSA">dGltYnJl</FRMT></TED>
    <TmstFirma>2026-02-05T10:15:00</TmstFirma>
  </Documento>
  {firma.format(id=id)}
</DTE>'''

elec_items = '''    <Detalle><NroLinDet>1</NroLinDet><CdgItem><TpoCodigo>INT1</TpoCodigo><VlrCodigo>EA-01</VlrCodigo></CdgItem><NmbItem>Consumo energía activa</NmbItem><DscItem>Medidor N.º 99887766 · lectura 45.210 a 46.444,5</DscItem><QtyItem>1234.5</QtyItem><UnmdItem>KWH</UnmdItem><PrcItem>65.43</PrcItem><MontoItem>80773</MontoItem></Detalle>
    <Detalle><NroLinDet>2</NroLinDet><NmbItem>Cargo fijo mensual</NmbItem><QtyItem>1</QtyItem><UnmdItem>UN</UnmdItem><PrcItem>19227</PrcItem><MontoItem>19227</MontoItem></Detalle>
'''
w("factura-electricidad.xml", '<?xml version="1.0" encoding="ISO-8859-1"?>\n' +
  dte("F1001T33", 33, 1001, elec_items, extra_iddoc="<FmaPago>2</FmaPago><FchVenc>2026-02-25</FchVenc><PeriodoDesde>2026-01-01</PeriodoDesde><PeriodoHasta>2026-01-31</PeriodoHasta>"))

comb_items = '''    <Detalle><NroLinDet>1</NroLinDet><NmbItem>Petróleo diésel</NmbItem><QtyItem>523.125</QtyItem><UnmdItem>LTS</UnmdItem><PrcItem>1012.5</PrcItem><MontoItem>529664</MontoItem></Detalle>
'''
w("factura-combustible-sin-namespace.xml", '<?xml version="1.0" encoding="UTF-8"?>\n' +
  dte("F2002T33", 33, 2002, comb_items, ns=False, rut_emisor="76333333-7", razon="Combustibles Demo Ltda.",
      totales='<MntNeto>529664</MntNeto><IVA>100636</IVA><MntTotal>630300</MntTotal>'), enc="utf-8")

nc_ref = '''    <Referencia><NroLinRef>1</NroLinRef><TpoDocRef>33</TpoDocRef><FolioRef>1001</FolioRef><FchRef>2026-02-05</FchRef><CodRef>3</CodRef><RazonRef>Corrige lectura de medidor</RazonRef></Referencia>
'''
nc_items = '''    <Detalle><NroLinDet>1</NroLinDet><NmbItem>Ajuste consumo energía activa</NmbItem><QtyItem>34.5</QtyItem><UnmdItem>kWh</UnmdItem><MontoItem>2257</MontoItem></Detalle>
'''
w("nota-credito.xml", '<?xml version="1.0" encoding="ISO-8859-1"?>\n' +
  dte("N55T61", 61, 55, nc_items, referencias=nc_ref, totales='<MntNeto>2257</MntNeto><IVA>429</IVA><MntTotal>2686</MntTotal>'))

exenta_items = '''    <Detalle><NroLinDet>1</NroLinDet><IndExe>1</IndExe><NmbItem>Transporte de pasajeros</NmbItem><QtyItem>320</QtyItem><UnmdItem>KM</UnmdItem><MontoItem>150000</MontoItem></Detalle>
'''
w("factura-exenta.xml", '<?xml version="1.0" encoding="ISO-8859-1"?>\n' +
  dte("E7T34", 34, 7, exenta_items, totales='<MntExe>150000</MntExe><MntTotal>150000</MntTotal>', rut_emisor="96555555-2", razon="Transportes Demo S.A."))

sin_cant = '''    <Detalle><NroLinDet>1</NroLinDet><NmbItem>Servicio de gas natural</NmbItem><DscItem>Consumo del período: 812 m3</DscItem><MontoItem>100000</MontoItem></Detalle>
'''
w("item-sin-cantidad.xml", '<?xml version="1.0" encoding="ISO-8859-1"?>\n' +
  dte("G9T33", 33, 9, sin_cant, rut_emisor="96555555-2", razon="Gas Demo S.A."))

w("rut-invalido.xml", '<?xml version="1.0" encoding="ISO-8859-1"?>\n' +
  dte("R1T33", 33, 1, elec_items, rut_emisor="76111111-5"))

d1 = dte("F3001T33", 33, 3001, elec_items)
d2 = dte("F3002T33", 33, 3002, elec_items).replace("<Folio>3002</Folio>", "")
d3 = dte("F3003T33", 33, 3003, comb_items, rut_emisor="76333333-7", razon="Combustibles Demo Ltda.")
w("envio-3-dte.xml", f'''<?xml version="1.0" encoding="ISO-8859-1"?>
<EnvioDTE xmlns="http://www.sii.cl/SiiDte" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" version="1.0">
  <SetDTE ID="SetDoc">
    <Caratula version="1.0"><RutEmisor>76111111-6</RutEmisor><RutEnvia>11111111-1</RutEnvia><RutReceptor>77222222-K</RutReceptor><FchResol>2014-08-22</FchResol><NroResol>80</NroResol><TmstFirmaEnv>2026-02-05T10:20:00</TmstFirmaEnv><SubTotDTE><TpoDTE>33</TpoDTE><NroDTE>3</NroDTE></SubTotDTE></Caratula>
    {d1}
    {d2}
    {d3}
  </SetDTE>
  {firma.format(id="SetDoc")}
</EnvioDTE>''')

w("boleta.xml", '''<?xml version="1.0" encoding="ISO-8859-1"?>
<EnvioBOLETA xmlns="http://www.sii.cl/SiiDte" version="1.0">
  <SetDTE ID="SetBol">
    <Caratula version="1.0"><RutEmisor>76333333-7</RutEmisor><RutEnvia>11111111-1</RutEnvia><RutReceptor>60803000-K</RutReceptor><FchResol>2020-01-01</FchResol><NroResol>0</NroResol><TmstFirmaEnv>2026-03-01T09:00:00</TmstFirmaEnv></Caratula>
    <DTE version="1.0">
      <Documento ID="B88T39">
        <Encabezado>
          <IdDoc><TipoDTE>39</TipoDTE><Folio>88</Folio><FchEmis>2026-03-01</FchEmis><IndServicio>3</IndServicio></IdDoc>
          <Emisor><RUTEmisor>76333333-7</RUTEmisor><RznSocEmisor>Estación de Servicio Demo</RznSocEmisor><GiroEmisor>Venta de combustibles</GiroEmisor></Emisor>
          <Receptor><RUTRecep>66666666-6</RUTRecep></Receptor>
          <Totales><MntNeto>33613</MntNeto><IVA>6387</IVA><MntTotal>40000</MntTotal></Totales>
        </Encabezado>
        <Detalle><NroLinDet>1</NroLinDet><NmbItem>Gasolina 95</NmbItem><QtyItem>30.12</QtyItem><UnmdItem>Litros</UnmdItem><MontoItem>40000</MontoItem></Detalle>
      </Documento>
    </DTE>
  </SetDTE>
</EnvioBOLETA>''')

w("xxe.xml", '''<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE DTE [ <!ENTITY secreto SYSTEM "file:///etc/passwd"> ]>
<DTE version="1.0"><Documento><Encabezado><IdDoc><TipoDTE>33</TipoDTE><Folio>1</Folio><FchEmis>2026-01-01</FchEmis></IdDoc><Emisor><RUTEmisor>76111111-6</RUTEmisor><RznSoc>&secreto;</RznSoc></Emisor></Encabezado></Documento></DTE>''', enc="utf-8")

lol = '<?xml version="1.0"?>\n<!DOCTYPE lolz [\n <!ENTITY lol "lol">\n'
for i in range(1,10):
    prev = "lol" if i==1 else f"lol{i-1}"
    lol += f' <!ENTITY lol{i} "' + (f"&{prev};"*10) + '">\n'
lol += ']>\n<DTE><Documento>&lol9;</Documento></DTE>'
w("billion-laughs.xml", lol, enc="utf-8")
w("no-es-dte.xml", '<?xml version="1.0" encoding="UTF-8"?>\n<Factura><Numero>1</Numero></Factura>', enc="utf-8")
print(sorted(os.listdir(M)))
