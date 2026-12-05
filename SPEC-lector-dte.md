# Spec: lector-dte

Módulo 2 de `MAPA-facturas-automaticas.md`. Estado: **implementado** (aprobada el 03/12/2026). Pendiente: criterio 3
(muestras reales), porque aún no hay XML de proveedores.

## Objetivo
Convertir el XML de un Documento Tributario Electrónico (DTE) del SII de Chile en datos tipados y confiables
que los módulos siguientes usan para decidir qué registro crear: quién emite, a quién, qué documento es
(tipo y folio), de qué fechas y período, qué ítems trae (cantidad y unidad) y a qué documentos hace referencia.

Es una **biblioteca pura**: recibe bytes y devuelve datos o errores. No usa la base de datos, no decide
categoría ni instalación (`reglas-asignacion`), no crea registros (`procesamiento-automatico`) y no recibe
archivos por HTTP (`recepcion-facturas`).

**Usuarios:** los módulos `procesamiento-automatico` y `panel-entregas` (código), y en última instancia el
administrador, que verá estos datos al revisar una factura «por asignar».

### Historias
1. Dado el XML de una factura electrónica (tipo 33) de un proveedor de electricidad, obtengo RUT y razón social
   del emisor, RUT y código interno del receptor (suele ser el N.º de cliente), folio, fecha de emisión, período
   facturado y cada ítem con cantidad y unidad (`QtyItem`/`UnmdItem`, p. ej. 1.234,5 `KWH`).
2. Dado un `EnvioDTE` con varios DTE y firmas, obtengo cada documento por separado; si uno está mal, los demás
   se leen igual y el malo trae su error.
3. Dada una nota de crédito (61) o débito (56), obtengo sus referencias (tipo, folio y código del documento
   que corrige), para que `procesamiento-automatico` decida qué hacer con ella.
4. Dado algo que no es un DTE (un PDF, un XML cualquiera, un XML malicioso), obtengo un error claro y nunca
   una excepción sin controlar ni un acceso a red o disco.

## Alcance

**Entra:**
- Raíces aceptadas: `DTE`, `EnvioDTE` (con `SetDTE` → n × `DTE`) y `EnvioBOLETA`. Con o sin el namespace
  `http://www.sii.cl/SiiDte` (se compara por nombre local).
- Codificación: la que declare el XML (el SII usa `ISO-8859-1`), con o sin BOM. Por eso la entrada son bytes,
  no un `string`.
- Todos los tipos de DTE se leen; se informa el tipo y su nombre (33 Factura electrónica, 34 Factura exenta,
  46 Factura de compra, 52 Guía de despacho, 56 Nota de débito, 61 Nota de crédito, 39/41 Boletas,
  110/111/112 Exportación). Qué tipos se procesan lo decide `procesamiento-automatico`.
- Campos (rutas relativas a `Documento`):

| Dato | Origen en el XML | Obligatorio |
|---|---|---|
| Tipo | `Encabezado/IdDoc/TipoDTE` | sí |
| Folio | `Encabezado/IdDoc/Folio` | sí |
| Fecha de emisión | `Encabezado/IdDoc/FchEmis` | sí |
| Período facturado | `Encabezado/IdDoc/PeriodoDesde`, `PeriodoHasta` | no |
| Fecha de vencimiento | `Encabezado/IdDoc/FchVenc` | no |
| Emisor | `Encabezado/Emisor/RUTEmisor`, `RznSoc` (o `RznSocEmisor` en boletas), `GiroEmis` | RUT y razón social |
| Receptor | `Encabezado/Receptor/RUTRecep`, `RznSocRecep`, `CdgIntRecep`, `DirRecep`, `CmnaRecep` | RUT |
| Totales | `Encabezado/Totales/MntNeto`, `MntExe`, `IVA`, `MntTotal` | `MntTotal` |
| Ítems | `Detalle/*`: `NroLinDet`, `CdgItem/TpoCodigo`+`VlrCodigo`, `NmbItem`, `DscItem`, `QtyItem`, `UnmdItem`, `PrcItem`, `MontoItem` | `NroLinDet`, `NmbItem`, `MontoItem` |
| Referencias | `Referencia/*`: `NroLinRef`, `TpoDocRef`, `FolioRef`, `FchRef`, `CodRef`, `RazonRef` | — |

- RUT normalizado a `12345678-K` (sin puntos, guion, K mayúscula) y **validado con su dígito verificador**
  (módulo 11). Un RUT con dígito inválido es un error del documento.
- Unidades: se devuelve el texto original y la unidad normalizada a las del motor (`kwh`, `l`, `m3`, …) con la
  misma tabla de alias que la importación CSV (se extrae a un lugar compartido). Unidad desconocida → normalizada
  `null`, original conservada: no es un error.
- Números con punto decimal (formato del SII), hasta 6 decimales en cantidades.

**No entra (fase 1):**
- Verificar la firma electrónica (XMLDSig) ni el timbre (`TED`). Quien envía ya está autenticado con la llave
  de su conexión; verificar firmas queda en el backlog.
- Consultar el estado del documento en el SII.
- Leer PDF, CFDI (México) o UBL.
- Deducir consumo desde texto libre (p. ej. «Consumo 1.234 kWh» dentro de `DscItem`): eso es una regla de
  `reglas-asignacion`, que recibe `Descripcion` tal cual.

## Diseño

### Interfaz pública
```csharp
namespace HuellaCarbono.Api.Facturas;

public static class LectorDte
{
    public const int TamanoMaximo = 2_000_000;   // bytes; un DTE típico pesa 5–50 KB
    public const int DocumentosMaximos = 500;     // por EnvioDTE
    public static ResultadoLecturaDte Leer(ReadOnlySpan<byte> xml);
}

public sealed record ResultadoLecturaDte(
    IReadOnlyList<DocumentoDte> Documentos,
    IReadOnlyList<ErrorDte> Errores);              // del archivo o de un documento (Indice)

public sealed record ErrorDte(string Codigo, string Mensaje, int? Indice = null, string? Campo = null);

public sealed record DocumentoDte(
    int Indice,                                    // posición dentro del envío (0 si es un DTE suelto)
    int Tipo, string NombreTipo, long Folio,
    DateOnly FechaEmision, DateOnly? FechaVencimiento, DateOnly? PeriodoDesde, DateOnly? PeriodoHasta,
    ParteDte Emisor, ParteDte Receptor,
    TotalesDte Totales,
    IReadOnlyList<ItemDte> Items,
    IReadOnlyList<ReferenciaDte> Referencias)
{
    public string Clave => $"{Emisor.Rut}/{Tipo}/{Folio}";   // identidad del documento ante el SII
    public bool EsNotaDeCredito => Tipo is 61 or 112;
    public bool EsNotaDeDebito => Tipo is 56 or 111;
}

public sealed record ParteDte(string Rut, string? RazonSocial, string? Giro = null,
    string? CodigoInterno = null, string? Direccion = null, string? Comuna = null);
public sealed record TotalesDte(decimal? Neto, decimal? Exento, decimal? Iva, decimal Total);
public sealed record ItemDte(int Linea, string Nombre, string? Descripcion,
    decimal? Cantidad, string? UnidadOriginal, string? Unidad,
    decimal? PrecioUnitario, decimal Monto, IReadOnlyList<CodigoItem> Codigos);
public sealed record CodigoItem(string Tipo, string Valor);
public sealed record ReferenciaDte(int Linea, string TipoDocumento, string? Folio, DateOnly? Fecha,
    int? CodigoReferencia, string? Razon);       // CodRef: 1 anula, 2 corrige texto, 3 corrige montos
```

### Errores (códigos estables, mensajes en español para la persona)
| Código | Cuándo | Nivel |
|---|---|---|
| `archivo_vacio` | 0 bytes | archivo |
| `archivo_grande` | > 2 MB | archivo |
| `no_es_xml` | no se puede leer como XML (p. ej. un PDF: se detecta `%PDF`) | archivo |
| `xml_no_permitido` | trae DTD/entidades (defensa XXE y «billion laughs») | archivo |
| `no_es_dte` | la raíz no es `DTE`, `EnvioDTE` ni `EnvioBOLETA` | archivo |
| `demasiados_documentos` | más de 500 DTE en un envío | archivo |
| `campo_faltante` | falta un campo obligatorio (indica `Campo`) | documento |
| `campo_invalido` | fecha, número o tipo con formato inválido (indica `Campo`) | documento |
| `rut_invalido` | dígito verificador incorrecto (indica `Campo`) | documento |

### Seguridad del parser
`XmlReader` con `DtdProcessing = Prohibit`, `XmlResolver = null`, `MaxCharactersFromEntities = 0`,
`MaxCharactersInDocument` acotado y `IgnoreComments/ProcessingInstructions`. Se lee en streaming hacia
`XDocument` solo después de esas restricciones. Nunca abre red ni archivos.

## Tech Stack
.NET 10, solo `System.Xml` / `System.Xml.Linq` de la biblioteca estándar. Sin dependencias nuevas.

## Commands
```
Pruebas del módulo:  dotnet test tests/HuellaCarbono.Api.Tests --filter "FullyQualifiedName~Dte"
Todas las pruebas:   dotnet test
Compilar:            dotnet build src/HuellaCarbono.Api
```

## Project Structure
```
src/HuellaCarbono.Api/Facturas/LectorDte.cs        → Leer() y el recorrido del XML
src/HuellaCarbono.Api/Facturas/ModelosDte.cs       → records públicos y nombres de tipos
src/HuellaCarbono.Api/Facturas/Rut.cs              → normalizar y validar RUT (módulo 11)
src/HuellaCarbono.Api/Importacion/Unidades.cs      → tabla de alias extraída de ValidadorImportacion (sin cambiar su comportamiento)
tests/HuellaCarbono.Api.Tests/LectorDteTests.cs
tests/HuellaCarbono.Api.Tests/RutTests.cs
tests/HuellaCarbono.Api.Tests/Muestras/dte/*.xml   → muestras (copiadas a la salida de la compilación)
docs/dte.md                                         → campos leídos, tipos y cómo agregar una muestra
```

## Code Style
Como `Importacion/LectorCsv.cs` y `LectorExcel.cs`: clase estática sin estado, records inmutables, errores
como datos (no excepciones) con mensajes que le dicen a la persona qué hacer.
```csharp
// El SII exige el dígito verificador: un RUT que no lo cumple indica un XML alterado o mal generado.
public static string? Normalizar(string? texto)
{
    var limpio = texto?.Replace(".", "").Replace(" ", "").ToUpperInvariant();
    if (limpio is null || limpio.Length < 3 || limpio[^2] != '-') return null;
    return int.TryParse(limpio[..^2], out var cuerpo) && Digito(cuerpo) == limpio[^1] ? limpio : null;
}
```

## Testing Strategy
Unitarias en `HuellaCarbono.Api.Tests` (xUnit, sin base de datos), con archivos de muestra:

| Muestra | Comprueba |
|---|---|
| `factura-electricidad.xml` (33, namespace, ISO-8859-1, tildes y ñ, `PeriodoDesde/Hasta`, `CdgIntRecep`, ítem `KWH`) | todos los campos; unidad `kwh`; textos con tildes intactos |
| `envio-3-dte.xml` (`EnvioDTE` firmado con 3 DTE; uno con folio faltante) | 2 documentos + 1 error con su índice; la firma se ignora |
| `factura-combustible-sin-namespace.xml` (ítem `LTS`, cantidad con 3 decimales) | sin namespace; unidad `l`; decimales exactos |
| `nota-credito.xml` (61 con referencia `CodRef` 3 a una 33) | `EsNotaDeCredito`; referencia completa |
| `factura-exenta.xml` (34, sin `MntNeto` ni `IVA`) | totales opcionales |
| `boleta.xml` (`EnvioBOLETA`, 39, `RznSocEmisor`) | variante de boletas |
| `item-sin-cantidad.xml` | cantidad y unidad `null`, sin error |
| `rut-invalido.xml` | `rut_invalido` con campo `RUTEmisor` |
| `xxe.xml`, `billion-laughs.xml` | `xml_no_permitido`, sin leer el disco ni colgarse |
| bytes de un PDF, XML no DTE, vacío, > 2 MB | `no_es_xml`, `no_es_dte`, `archivo_vacio`, `archivo_grande` |

Además: RUT (válidos con K y 0, con puntos, inválidos), y que `ValidadorImportacion` siga pasando todas sus
pruebas tras extraer la tabla de unidades. Rendimiento: un envío de 2 MB se lee en menos de 500 ms.

**Muestras reales:** las sintéticas siguen el formato oficial del SII, pero antes de dar el módulo por
cerrado hay que pasar al menos 3 XML reales de tus proveedores (electricidad, combustible, gas), anonimizados.

## Boundaries
- **Siempre:** prohibir DTD y resolución externa; leer por bytes respetando la codificación declarada;
  devolver errores como datos; conservar el texto original de unidades y descripciones; validar el RUT.
- **Preguntar antes:** agregar verificación de firma o consulta al SII; aceptar otros formatos (CFDI, UBL);
  agregar dependencias; cambiar la tabla de unidades de la importación.
- **Nunca:** acceder a red, disco o base de datos desde el lector; lanzar excepciones por contenido del archivo;
  guardar en el repositorio XML reales sin anonimizar (RUT de personas, direcciones, nombres).

## Success Criteria
1. Las muestras de la tabla dan exactamente los datos y errores esperados.
2. Ningún archivo de entrada (incluidos XXE, «billion laughs», PDF y bytes al azar) produce una excepción:
   prueba con 1.000 entradas aleatorias y mutaciones de las muestras.
3. 3 XML reales anonimizados de tus proveedores se leen sin errores y con la cantidad y unidad de consumo
   en algún ítem (o se documenta en `docs/dte.md` qué proveedor la trae solo en texto).
4. `dotnet test` pasa completo.

## Open Questions
1. **Muestras reales:** ¿puedes compartir 3–4 XML de DTE de tus proveedores (electricidad, combustible, gas)?
   Los anonimizo antes de guardarlos. Sin ellas el módulo se construye y prueba, pero el criterio 3 queda pendiente.
2. **Notas de crédito/débito** (pregunta del mapa): el lector ya las lee con sus referencias; la decisión de
   aplicarlas o rechazarlas se toma en `procesamiento-automatico`, así que no bloquea este módulo.
3. **Varios ítems de consumo** (pregunta del mapa): el lector entrega todos los ítems; cuál(es) se usan lo
   deciden `reglas-asignacion` y `procesamiento-automatico`. Tampoco bloquea.
