import { useEffect, useRef, useState, type ChangeEvent } from "react";
import { api } from "../api";
import { base64 } from "../archivos";
import { formatoCantidad, formatoFecha } from "../formato";
import type { DatosReglaInstalacion, DatosReglaProveedor, DocumentoProbado, ResultadoPrueba } from "../tipos";
import { t, tj, tn } from "../i18n";

// Origen de la instalación elegida, en palabras.
const ORIGEN: Record<string, string> = {
  codigo_cliente: t("por N.º de cliente"),
  item: t("por texto del ítem"),
  direccion: t("por dirección"),
  defecto: t("por defecto del proveedor"),
  unica: t("única instalación"),
};

type Props = {
  // Abre el formulario de regla ya rellenado con los datos de la factura.
  crearReglaProveedor: (d: Partial<DatosReglaProveedor>) => void;
  crearReglaInstalacion: (d: Partial<DatosReglaInstalacion>) => void;
};

// «Probar con una factura»: lee un XML de DTE y muestra qué registros se crearían con las reglas actuales,
// o qué regla falta. No guarda nada.
// `recargar` cambia cuando se guarda o elimina una regla: la última factura se vuelve a probar sola.
export function ProbarFactura({ crearReglaProveedor, crearReglaInstalacion, recargar }: Props & { recargar: number }) {
  const [archivo, setArchivo] = useState<{ nombre: string; contenido: string } | null>(null);
  const [resultado, setResultado] = useState<ResultadoPrueba | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [probando, setProbando] = useState(false);

  async function probar(a: { nombre: string; contenido: string }) {
    setProbando(true);
    setError(null);
    try {
      setResultado(await api.probarFactura(a.nombre, a.contenido));
    } catch (e) {
      setResultado(null);
      setError(e instanceof Error ? e.message : t("No se pudo probar la factura."));
    } finally {
      setProbando(false);
    }
  }
  const ultimo = useRef(archivo);
  ultimo.current = archivo;
  useEffect(() => {
    if (ultimo.current) probar(ultimo.current);
  }, [recargar]);

  async function elegir(e: ChangeEvent<HTMLInputElement>) {
    const elegido = e.target.files?.[0];
    if (!elegido) return;
    const a = { nombre: elegido.name, contenido: base64(await elegido.arrayBuffer()) };
    setArchivo(a);
    probar(a);
  }

  return (
    <div className="probar">
      <label className="campo">
        <span>{t("Factura electrónica (XML del SII)")}</span>
        <input type="file" accept=".xml,text/xml,application/xml" onChange={elegir} />
        <small className="ayuda">
          {tj("Se lee y se aplican las reglas actuales, sin guardar nada. Para probar con datos de ejemplo usa los XML de la base {base} (vista {vista}).", {
            base: <code>erp_demo</code>, vista: <code>factura_xml</code>,
          })}
        </small>
      </label>
      {probando && <p className="ayuda" role="status">{t("Probando la factura…")}</p>}
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {resultado && !probando && (
        <div className="probar__resultado" aria-live="polite">
          {resultado.errores.map((e, i) => (
            <p key={i} className="mensaje mensaje--error">
              {e.indice !== null && t("Documento {n}: ", { n: e.indice + 1 })}{e.mensaje}
            </p>
          ))}
          {resultado.documentos.map((d) => (
            <DocumentoProbadoTarjeta key={d.indice} documento={d}
              crearReglaProveedor={crearReglaProveedor} crearReglaInstalacion={crearReglaInstalacion} />
          ))}
        </div>
      )}
    </div>
  );
}

export function DocumentoProbadoTarjeta({ documento: d, crearReglaProveedor, crearReglaInstalacion }: Props & { documento: DocumentoProbado }) {
  const listo = d.registros.length > 0;
  if (d.nota) {
    return (
      <article className="tarjeta probar__documento">
        <header className="probar__cabecera">
          <div>
            <h3 className="probar__titulo">{d.nombreTipo} N.º {d.folio}</h3>
            <p className="ayuda">{d.emisor.razonSocial ?? t("Proveedor")} · {t("RUT {rut}", { rut: d.emisor.rut })} · {t("emitida el {fecha}", { fecha: formatoFecha(d.fechaEmision) })}</p>
          </div>
          <span className={d.nota.corrige ? "estado estado--ok" : "estado estado--aviso"}>{d.nota.corrige ? t("Se aplica sola") : t("Ajuste manual")}</span>
        </header>
        <p>{d.nota.efecto}</p>
      </article>
    );
  }
  const itemConUnidad = d.items.find((i) => i.unidad);
  return (
    <article className="tarjeta probar__documento">
      <header className="probar__cabecera">
        <div>
          <h3 className="probar__titulo">{d.nombreTipo} N.º {d.folio}</h3>
          <p className="ayuda">
            {d.emisor.razonSocial ?? t("Proveedor")} · {t("RUT {rut}", { rut: d.emisor.rut })} · {t("emitida el {fecha}", { fecha: formatoFecha(d.fechaEmision) })}
            {d.receptor.codigoInterno && <> · {t("N.º de cliente {codigo}", { codigo: d.receptor.codigoInterno })}</>}
          </p>
        </div>
        <span className={listo ? "estado estado--ok" : "estado estado--aviso"}>
          {listo ? tn(d.registros.length, "1 registro", "{n} registros") : t("Por asignar")}
        </span>
      </header>

      {listo && (
        <div className="tabla__envoltorio">
          <table className="tabla">
            <caption className="solo-lectores">{t("Registros que se crearían")}</caption>
            <thead>
              <tr>
                <th scope="col">{t("Categoría")}</th>
                <th scope="col">{t("Instalación")}</th>
                <th scope="col">{t("Cantidad")}</th>
                <th scope="col">{t("Período")}</th>
                <th scope="col">{t("Documento")}</th>
              </tr>
            </thead>
            <tbody>
              {d.registros.map((r) => (
                <tr key={r.documento}>
                  <td>{r.categoria}</td>
                  <td>{r.instalacion} <small className="ayuda">({ORIGEN[r.origenInstalacion]})</small></td>
                  <td>{formatoCantidad(r.cantidad)} {r.unidad}</td>
                  <td>{formatoFecha(r.fechaInicio)}{r.fechaFin !== r.fechaInicio && ` – ${formatoFecha(r.fechaFin)}`}</td>
                  <td><code>{r.documento}</code></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {d.pendientes.length > 0 && (
        <ul className="probar__pendientes">
          {d.pendientes.map((p, i) => (
            <li key={i}>
              <span>{p.mensaje}</span>
              {p.codigo === "sin_regla_proveedor" && (
                <button type="button" className="boton boton--chico boton--secundario"
                  onClick={() => crearReglaProveedor({
                    rutEmisor: d.emisor.rut,
                    nombre: d.emisor.razonSocial,
                    unidad: itemConUnidad?.unidad ?? null,
                  })}>
                  {t("Crear regla de proveedor")}
                </button>
              )}
              {p.codigo === "sin_instalacion" && (
                <button type="button" className="boton boton--chico boton--secundario"
                  onClick={() => crearReglaInstalacion(d.receptor.codigoInterno
                    ? { campo: "codigo_cliente", valor: d.receptor.codigoInterno, rutEmisor: d.emisor.rut }
                    : { campo: "direccion", valor: d.receptor.direccion ?? "", rutEmisor: d.emisor.rut })}>
                  {t("Crear regla de instalación")}
                </button>
              )}
            </li>
          ))}
        </ul>
      )}

      {d.ignorados.length > 0 && (
        <p className="ayuda">
          {t("Ítems ignorados (sin regla): {items}.", { items: d.ignorados.map((i) => `«${i.nombre}»`).join(", ") })}
        </p>
      )}
    </article>
  );
}
