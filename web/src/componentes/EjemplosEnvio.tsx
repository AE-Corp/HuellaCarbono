import { useState } from "react";

// Cómo enviar facturas a POST /entrada/facturas desde las herramientas más comunes. Con la llave recién creada
// los ejemplos quedan listos para copiar; sin ella (ya no se puede volver a mostrar) se usa <llave>.

type Herramienta = "curl" | "n8n" | "make" | "power";
const NOMBRES: Record<Herramienta, string> = { curl: "curl / script", n8n: "n8n", make: "Make", power: "Power Automate" };

function Codigo({ texto }: { texto: string }) {
  const [copiado, setCopiado] = useState(false);
  async function copiar() {
    try {
      await navigator.clipboard.writeText(texto);
      setCopiado(true);
      setTimeout(() => setCopiado(false), 2000);
    } catch {
      // Sin permiso de portapapeles: el texto sigue seleccionable a mano.
    }
  }
  return (
    <div className="ejemplos__codigo">
      <pre className="estado-conexion__codigo"><code>{texto}</code></pre>
      <button type="button" className="boton boton--chico boton--secundario" onClick={copiar}>
        {copiado ? "Copiado" : "Copiar"}
      </button>
    </div>
  );
}

export function EjemplosEnvio({ urlBase, llave }: { urlBase: string; llave?: string }) {
  const [herramienta, setHerramienta] = useState<Herramienta>("curl");
  const k = llave ?? "<llave>";
  const url = `${urlBase}/facturas`;
  const autorizacion = `Bearer ${k}`;

  return (
    <div className="ejemplos">
      <div className="segmentado filtro-estado" role="group" aria-label="Herramienta">
        {(Object.keys(NOMBRES) as Herramienta[]).map((h) => (
          <button key={h} type="button" aria-pressed={herramienta === h}
            className={`boton boton--chico ${herramienta === h ? "" : "boton--secundario"}`} onClick={() => setHerramienta(h)}>
            {NOMBRES[h]}
          </button>
        ))}
      </div>

      {herramienta === "curl" && (
        <>
          <p className="estado-conexion__detalle">Envía el XML de la factura tal cual (un archivo puede traer varias):</p>
          <Codigo texto={`curl -X POST "${url}" \\
  -H "Authorization: ${autorizacion}" \\
  -H "Content-Type: application/xml" \\
  -H "X-Archivo: factura-1001.xml" \\
  --data-binary @factura-1001.xml`} />
          <p className="estado-conexion__detalle">O como JSON, si la herramienta solo maneja texto:</p>
          <Codigo texto={`curl -X POST "${url}" \\
  -H "Authorization: ${autorizacion}" \\
  -H "Content-Type: application/json" \\
  -d "{\\"archivo\\":\\"factura-1001.xml\\",\\"contenidoBase64\\":\\"$(base64 < factura-1001.xml | tr -d '\\n')\\"}"`} />
        </>
      )}

      {herramienta === "n8n" && (
        <ol className="ejemplos__pasos">
          <li>Un disparador que traiga el archivo (Google Drive, correo, FTP…) como dato binario.</li>
          <li>Nodo <strong>HTTP Request</strong>: método <code>POST</code>, URL <code>{url}</code>.</li>
          <li>
            <em>Send Headers</em>: <code>Authorization</code> = <code>{autorizacion}</code> y <code>X-Archivo</code> ={" "}
            <code>{"{{ $binary.data.fileName }}"}</code>.
          </li>
          <li><em>Send Body</em>: tipo <strong>n8n Binary File</strong>, campo <code>data</code>.</li>
        </ol>
      )}

      {herramienta === "make" && (
        <ol className="ejemplos__pasos">
          <li>Un módulo que traiga el archivo (Google Drive «Download a file», correo, Dropbox…).</li>
          <li>Módulo <strong>HTTP › Make a request</strong>: URL <code>{url}</code>, método <code>POST</code>.</li>
          <li>Header <code>Authorization</code> = <code>{autorizacion}</code>.</li>
          <li>
            Body type <strong>Multipart/form-data</strong>, un campo de tipo <em>File</em> con el nombre y los datos del
            archivo del módulo anterior.
          </li>
        </ol>
      )}

      {herramienta === "power" && (
        <ol className="ejemplos__pasos">
          <li>Un desencadenador de archivo (OneDrive o SharePoint «Cuando se crea un archivo») y «Obtener contenido de archivo».</li>
          <li>Acción <strong>HTTP</strong> (conector premium): método <code>POST</code>, URI <code>{url}</code>.</li>
          <li>Encabezados:
          <Codigo texto={`{
  "Authorization": "${autorizacion}",
  "Content-Type": "application/json"
}`} /></li>
          <li>Cuerpo (ajusta el nombre de la acción si es otro):
          <Codigo texto={`{
  "archivo": "@{triggerOutputs()?['headers/x-ms-file-name']}",
  "contenidoBase64": "@{body('Obtener_contenido_de_archivo')?['$content']}"
}`} /></li>
        </ol>
      )}

      <p className="ayuda">
        Respuesta: <code>201</code> con el número de entrega y las facturas leídas; <code>422</code> si el archivo no es
        una factura válida. Reenviar el mismo archivo no lo duplica. Cada factura aparece en «Facturas recibidas».
      </p>
    </div>
  );
}
