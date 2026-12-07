import { useState } from "react";
import { t, tj } from "../i18n";

// Cómo enviar facturas a POST /entrada/facturas desde las herramientas más comunes. Con la llave recién creada
// los ejemplos quedan listos para copiar; sin ella (ya no se puede volver a mostrar) se usa <llave>.

type Herramienta = "curl" | "n8n" | "make" | "power";
const NOMBRES: Record<Herramienta, string> = { curl: t("curl / script"), n8n: "n8n", make: "Make", power: "Power Automate" };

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
        {copiado ? t("Copiado") : t("Copiar")}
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
      <div className="segmentado filtro-estado" role="group" aria-label={t("Herramienta")}>
        {(Object.keys(NOMBRES) as Herramienta[]).map((h) => (
          <button key={h} type="button" aria-pressed={herramienta === h}
            className={`boton boton--chico ${herramienta === h ? "" : "boton--secundario"}`} onClick={() => setHerramienta(h)}>
            {NOMBRES[h]}
          </button>
        ))}
      </div>

      {herramienta === "curl" && (
        <>
          <p className="estado-conexion__detalle">{t("Envía el XML de la factura tal cual (un archivo puede traer varias):")}</p>
          <Codigo texto={`curl -X POST "${url}" \\
  -H "Authorization: ${autorizacion}" \\
  -H "Content-Type: application/xml" \\
  -H "X-Archivo: factura-1001.xml" \\
  --data-binary @factura-1001.xml`} />
          <p className="estado-conexion__detalle">{t("O como JSON, si la herramienta solo maneja texto:")}</p>
          <Codigo texto={`curl -X POST "${url}" \\
  -H "Authorization: ${autorizacion}" \\
  -H "Content-Type: application/json" \\
  -d "{\\"archivo\\":\\"factura-1001.xml\\",\\"contenidoBase64\\":\\"$(base64 < factura-1001.xml | tr -d '\\n')\\"}"`} />
        </>
      )}

      {herramienta === "n8n" && (
        <ol className="ejemplos__pasos">
          <li>{t("Un disparador que traiga el archivo (Google Drive, correo, FTP…) como dato binario.")}</li>
          <li>{tj("Nodo {nodo}: método {metodo}, URL {url}.", { nodo: <strong>HTTP Request</strong>, metodo: <code>POST</code>, url: <code>{url}</code> })}</li>
          <li>
            {tj("{seccion}: {h1} = {v1} y {h2} = {v2}.", {
              seccion: <em>Send Headers</em>, h1: <code>Authorization</code>, v1: <code>{autorizacion}</code>,
              h2: <code>X-Archivo</code>, v2: <code>{"{{ $binary.data.fileName }}"}</code>,
            })}
          </li>
          <li>{tj("{seccion}: tipo {tipo}, campo {campo}.", { seccion: <em>Send Body</em>, tipo: <strong>n8n Binary File</strong>, campo: <code>data</code> })}</li>
        </ol>
      )}

      {herramienta === "make" && (
        <ol className="ejemplos__pasos">
          <li>{t("Un módulo que traiga el archivo (Google Drive «Download a file», correo, Dropbox…).")}</li>
          <li>{tj("Módulo {modulo}: URL {url}, método {metodo}.", { modulo: <strong>HTTP › Make a request</strong>, url: <code>{url}</code>, metodo: <code>POST</code> })}</li>
          <li>{tj("Header {h} = {v}.", { h: <code>Authorization</code>, v: <code>{autorizacion}</code> })}</li>
          <li>
            {tj("Body type {tipo}, un campo de tipo {file} con el nombre y los datos del archivo del módulo anterior.", {
              tipo: <strong>Multipart/form-data</strong>, file: <em>File</em>,
            })}
          </li>
        </ol>
      )}

      {herramienta === "power" && (
        <ol className="ejemplos__pasos">
          <li>{t("Un desencadenador de archivo (OneDrive o SharePoint «Cuando se crea un archivo») y «Obtener contenido de archivo».")}</li>
          <li>{tj("Acción {accion} (conector premium): método {metodo}, URI {url}.", { accion: <strong>HTTP</strong>, metodo: <code>POST</code>, url: <code>{url}</code> })}</li>
          <li>{t("Encabezados:")}
          <Codigo texto={`{
  "Authorization": "${autorizacion}",
  "Content-Type": "application/json"
}`} /></li>
          <li>{t("Cuerpo (ajusta el nombre de la acción si es otro):")}
          <Codigo texto={`{
  "archivo": "@{triggerOutputs()?['headers/x-ms-file-name']}",
  "contenidoBase64": "@{body('Obtener_contenido_de_archivo')?['$content']}"
}`} /></li>
        </ol>
      )}

      <p className="ayuda">
        {tj("Respuesta: {ok} con el número de entrega y las facturas leídas; {error} si el archivo no es una factura válida. Reenviar el mismo archivo no lo duplica. Cada factura aparece en «Facturas recibidas».", {
          ok: <code>201</code>, error: <code>422</code>,
        })}
      </p>
    </div>
  );
}
