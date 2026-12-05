# Lectura de facturas electrónicas (DTE del SII)

`src/HuellaCarbono.Api/Facturas/LectorDte.cs` convierte el XML de un Documento Tributario Electrónico de Chile
en datos tipados. Es una biblioteca pura (sin red, disco ni base de datos). Spec: `SPEC-lector-dte.md`.

## Qué acepta
- Raíz `DTE` (un documento), `EnvioDTE` o `EnvioBOLETA` (`SetDTE` con hasta 500 DTE). Con o sin el namespace
  `http://www.sii.cl/SiiDte`.
- La codificación que declare el XML (el SII usa ISO-8859-1; también UTF-8 y windows-1252). Hasta 2 MB.
- Todos los tipos de DTE. La firma (`Signature`) y el timbre (`TED`) se ignoran: **no se verifican**.
- No se aceptan XML con DTD o entidades (`xml_no_permitido`): un DTE real nunca los trae y son la vía de
  ataques XXE y «billion laughs».

## Qué devuelve
`ResultadoLecturaDte { Documentos, Errores }`. Si un DTE de un envío está mal, los demás se leen igual y el
error trae el `Indice` (posición en el archivo, desde 0) y el `Campo` del SII.

| Dato | Campo del SII (bajo `Documento/Encabezado`) |
|---|---|
| Tipo, folio | `IdDoc/TipoDTE`, `IdDoc/Folio` |
| Fechas | `IdDoc/FchEmis`, `FchVenc`, `PeriodoDesde`, `PeriodoHasta` |
| Emisor | `Emisor/RUTEmisor`, `RznSoc` o `RznSocEmisor`, `GiroEmis` o `GiroEmisor` |
| Receptor | `Receptor/RUTRecep`, `RznSocRecep`, `GiroRecep`, `CdgIntRecep` (suele ser el N.º de cliente), `DirRecep`, `CmnaRecep` |
| Totales | `Totales/MntNeto`, `MntExe`, `IVA`, `MntTotal` |
| Ítems | `Documento/Detalle`: `NroLinDet`, `CdgItem`, `NmbItem`, `DscItem`, `QtyItem`, `UnmdItem`, `PrcItem`, `MontoItem` |
| Referencias | `Documento/Referencia`: `NroLinRef`, `TpoDocRef`, `FolioRef`, `FchRef`, `CodRef` (1 anula, 2 corrige texto, 3 corrige montos), `RazonRef` |

- Los RUT se devuelven como `12345678-K` y se valida su dígito verificador (`rut_invalido` si no cuadra).
- Las unidades se devuelven tal como vienen (`UnidadOriginal`) y normalizadas a las del motor (`Unidad`: `kwh`,
  `l`, `m3`…) con la misma tabla que la importación CSV (`Importacion/Unidades.cs`). Una unidad desconocida
  (`UN`, `KW`) queda con `Unidad = null`: no es un error.
- `Clave` (`RUT emisor/tipo/folio`) identifica el documento ante el SII; la usa `procesamiento-automatico`
  para saber si una factura es nueva o una actualización.

## Errores
`archivo_vacio`, `archivo_grande`, `no_es_xml`, `xml_no_permitido`, `no_es_dte`, `demasiados_documentos`
(del archivo) y `campo_faltante`, `campo_invalido`, `rut_invalido` (de un documento, con `Indice` y `Campo`).

## Muestras de prueba
`tests/HuellaCarbono.Api.Tests/Muestras/dte/` tiene muestras **sintéticas**: RUT y empresas ficticios con el
formato del SII. Se regeneran con:
```bash
python3 tests/HuellaCarbono.Api.Tests/Herramientas/generar_muestras_dte.py tests/HuellaCarbono.Api.Tests/Muestras/dte
```

### Agregar una muestra real
Las muestras reales de proveedores son las que confirman que el lector entiende cómo cada uno informa el
consumo (criterio 3 de la spec, **pendiente**: aún no hay XML reales). Para agregar una:
1. Anonimiza el receptor (RUT, razón social, dirección, `CdgIntRecep`) y cualquier dato de personas. El RUT
   ficticio debe tener un dígito verificador válido.
2. Guárdala en `Muestras/dte/real-<proveedor>-<tipo>.xml` conservando la codificación original.
3. Agrega una prueba en `LectorDteTests.cs` que verifique el ítem de consumo (cantidad y unidad) y anota abajo
   cómo lo informa ese proveedor.

| Proveedor | Tipo de servicio | Dónde viene el consumo |
|---|---|---|
| *(pendiente)* | | |
