import { useState, type ChangeEvent } from "react";
import { api, type ArchivoImportacion } from "../api";
import { formatoCantidad } from "../formato";
import type { Categoria, InformeImportacion, Instalacion, Periodo } from "../tipos";
import { Dialogo } from "./Dialogo";
import { Icono } from "./Icono";

type Props = {
  abierto: boolean;
  periodo: Periodo;
  instalaciones: Instalacion[];
  categorias: Categoria[];
  onCerrar: () => void;
  onImportado: (creados: number) => void;
};

const TAMANO_MAXIMO = 2_000_000;

const COLUMNAS: [string, string][] = [
  ["instalacion", "Nombre de la instalación, tal como aparece en Instalaciones"],
  ["categoria", "Código (p. ej. S2_ELEC) o nombre de la categoría"],
  ["fecha_inicio", "dd/mm/aaaa, dentro del año del período"],
  ["fecha_fin", "dd/mm/aaaa, igual o posterior al inicio"],
  ["cantidad", "Número mayor que cero, con coma decimal (1500,5)"],
  ["unidad", "l, gal, m3, kwh, mwh, km, kg, t, usd…"],
  ["documento", "Opcional: número de factura (no se puede repetir)"],
];

// Celda CSV con punto y coma (lo que abre bien Excel en español).
const celda = (v: string | number) => {
  const t = String(v);
  return /[;"\n\r]/.test(t) ? `"${t.replace(/"/g, '""')}"` : t;
};

// Descarga texto como CSV con BOM, para que Excel reconozca las tildes.
function descargarCsv(nombre: string, filas: (string | number)[][]) {
  const texto = "﻿" + filas.map((f) => f.map(celda).join(";")).join("\r\n") + "\r\n";
  const url = URL.createObjectURL(new Blob([texto], { type: "text/csv;charset=utf-8" }));
  const enlace = document.createElement("a");
  enlace.href = url;
  enlace.download = nombre;
  enlace.click();
  URL.revokeObjectURL(url);
}

// Excel en Windows suele guardar el CSV en Windows-1252 (no UTF-8): si no es UTF-8 válido, se lee así.
function leerTexto(bytes: ArrayBuffer): string {
  try {
    return new TextDecoder("utf-8", { fatal: true }).decode(bytes);
  } catch {
    return new TextDecoder("windows-1252").decode(bytes);
  }
}

function base64(bytes: ArrayBuffer): string {
  const arreglo = new Uint8Array(bytes);
  let binario = "";
  // Por tramos: String.fromCharCode con millones de argumentos desborda la pila.
  for (let i = 0; i < arreglo.length; i += 0x8000) {
    binario += String.fromCharCode(...arreglo.subarray(i, i + 0x8000));
  }
  return btoa(binario);
}

async function leerArchivo(archivo: File): Promise<ArchivoImportacion> {
  const nombre = archivo.name;
  if (/\.xls$/i.test(nombre)) {
    throw new Error("Los .xls antiguos no se pueden leer. Ábrelo en Excel y guárdalo como .xlsx (Libro de Excel) o como CSV.");
  }
  const bytes = await archivo.arrayBuffer();
  return /\.xlsx$/i.test(nombre)
    ? { nombre, formato: "xlsx", contenido: base64(bytes) }
    : { nombre, formato: "csv", contenido: leerTexto(bytes) };
}

// Descarga un archivo recibido de la API.
function guardar(archivo: Blob, nombre: string) {
  const url = URL.createObjectURL(archivo);
  const enlace = document.createElement("a");
  enlace.href = url;
  enlace.download = nombre;
  enlace.click();
  URL.revokeObjectURL(url);
}

export function ImportarRegistros({ abierto, periodo, instalaciones, categorias, onCerrar, onImportado }: Props) {
  const [archivo, setArchivo] = useState<ArchivoImportacion | null>(null);
  const [descargando, setDescargando] = useState(false);
  const [informe, setInforme] = useState<InformeImportacion | null>(null);
  const [estado, setEstado] = useState<"inicio" | "validando" | "importando">("inicio");
  const [error, setError] = useState<string | null>(null);
  // Cambia la key del input para poder volver a elegir el mismo archivo después de corregirlo.
  const [claveInput, setClaveInput] = useState(0);

  function reiniciar() {
    setArchivo(null);
    setInforme(null);
    setError(null);
    setEstado("inicio");
    setClaveInput((k) => k + 1);
  }

  const cerrar = () => {
    if (estado === "importando") return;
    reiniciar();
    onCerrar();
  };

  async function elegir(e: ChangeEvent<HTMLInputElement>) {
    const elegido = e.target.files?.[0];
    if (!elegido) return;
    setInforme(null);
    setError(null);
    if (elegido.size > TAMANO_MAXIMO) {
      setError("El archivo supera los 2 MB. Divídelo en varios archivos.");
      return;
    }
    setEstado("validando");
    try {
      const leido = await leerArchivo(elegido);
      setArchivo(leido);
      setInforme(await api.validarImportacion(periodo.id, leido));
    } catch (err) {
      setError(err instanceof Error ? err.message : "No se pudo leer el archivo.");
    } finally {
      setEstado("inicio");
    }
  }

  async function importar() {
    if (!archivo) return;
    setEstado("importando");
    setError(null);
    try {
      const { creados } = await api.importar(periodo.id, archivo);
      reiniciar();
      onImportado(creados);
    } catch (err) {
      setError(err instanceof Error ? err.message : "No se pudo importar el archivo.");
      setEstado("inicio");
    }
  }

  async function descargarPlantillaExcel() {
    setDescargando(true);
    setError(null);
    try {
      const { archivo: xlsx, nombre } = await api.plantillaImportacion(periodo.id);
      guardar(xlsx, nombre);
    } catch (err) {
      setError(err instanceof Error ? err.message : "No se pudo descargar la plantilla.");
    } finally {
      setDescargando(false);
    }
  }

  function descargarPlantillaCsv() {
    const instalacion = instalaciones[0]?.nombre ?? "Nombre de la instalación";
    const a = periodo.anio;
    descargarCsv(`plantilla-registros-${a}.csv`, [
      COLUMNAS.map(([c]) => c),
      [instalacion, "S2_ELEC", `01/01/${a}`, `31/01/${a}`, "12500,5", "kwh", "FAC-0001"],
      [instalacion, "S1_COMB_MOVIL", `01/01/${a}`, `31/01/${a}`, "850", "l", ""],
    ]);
  }

  function descargarErrores() {
    if (!informe || !archivo) return;
    descargarCsv(`errores-${archivo.nombre.replace(/\.(csv|xlsx)$/i, "")}.csv`, [
      ["fila", "columna", "problema"],
      ...informe.errores.map((e) => [e.fila, e.columna ?? "", e.mensaje]),
    ]);
  }

  const conErrores = informe !== null && informe.totalErrores > 0;
  const filasConError = informe ? new Set(informe.errores.map((e) => e.fila)).size : 0;

  return (
    <Dialogo abierto={abierto} onCerrar={cerrar} variante="lateral" titulo="Importar registros"
      descripcion={`Los registros se agregan al período ${periodo.anio} en borrador. Si alguna fila tiene un error no se importa ninguna: corrige el archivo y vuelve a cargarlo.`}>
      <div className="formulario importar">
        <section className="grupo" aria-labelledby="importar-formato">
          <h3 id="importar-formato" className="importar__titulo">1. Prepara el archivo</h3>
          <p className="ayuda">
            Un archivo Excel (.xlsx) o CSV, con una fila por registro y esta cabecera. La plantilla Excel trae listas
            desplegables con tus instalaciones, categorías y unidades.
          </p>
          <dl className="importar__columnas">
            {COLUMNAS.map(([c, d]) => (
              <div key={c}>
                <dt><code>{c}</code></dt>
                <dd>{d}</dd>
              </div>
            ))}
          </dl>
          <details className="importar__codigos">
            <summary>Códigos de categoría</summary>
            <ul>
              {categorias.map((c) => (
                <li key={c.id}><code>{c.codigo}</code> {c.nombre}</li>
              ))}
            </ul>
          </details>
          <div className="formulario__acciones">
            <button className="boton boton--secundario" type="button" onClick={descargarPlantillaExcel} disabled={descargando}>
              <Icono nombre="descarga" />
              {descargando ? "Generando…" : "Plantilla Excel"}
            </button>
            <button className="boton boton--secundario" type="button" onClick={descargarPlantillaCsv}>
              Plantilla CSV
            </button>
          </div>
        </section>

        <section className="grupo" aria-labelledby="importar-archivo">
          <h3 id="importar-archivo" className="importar__titulo">2. Carga y revisa</h3>
          <label className="campo">
            <span>Archivo Excel o CSV</span>
            <input key={claveInput} type="file"
              accept=".xlsx,.csv,text/csv,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
              onChange={elegir}
              disabled={estado !== "inicio"} />
          </label>
          {estado === "validando" && <p className="ayuda" role="status">Revisando el archivo…</p>}
          {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}

          {informe && conErrores && (
            <>
              <p className="mensaje mensaje--error" role="alert">
                {filasConError === 1 ? "1 fila tiene" : `${filasConError} filas tienen`} errores
                (de {informe.filas}). Corrige el archivo y vuelve a cargarlo: no se importa nada hasta que no haya errores.
              </p>
              <div className="tabla__envoltorio importar__errores">
                <table className="tabla">
                  <caption className="solo-lectores">Errores del archivo</caption>
                  <thead>
                    <tr>
                      <th scope="col" className="tabla__num">Fila</th>
                      <th scope="col">Columna</th>
                      <th scope="col">Problema</th>
                    </tr>
                  </thead>
                  <tbody>
                    {informe.errores.map((e, i) => (
                      <tr key={i}>
                        <td className="tabla__num">{e.fila}</td>
                        <td>{e.columna ? <code>{e.columna}</code> : "—"}</td>
                        <td>{e.mensaje}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              {informe.totalErrores > informe.errores.length && (
                <p className="ayuda">Se muestran los primeros {informe.errores.length} de {informe.totalErrores} errores.</p>
              )}
              <div className="formulario__acciones">
                <button className="boton boton--secundario" type="button" onClick={descargarErrores}>
                  <Icono nombre="descarga" />
                  Descargar errores
                </button>
                <button className="boton boton--secundario" type="button" onClick={reiniciar}>
                  Elegir otro archivo
                </button>
              </div>
            </>
          )}

          {informe && !conErrores && (
            <>
              <p className="mensaje mensaje--ok" role="status">
                {informe.validas === 1 ? "1 registro listo" : `${informe.validas} registros listos`} para importar.
              </p>
              <ul className="importar__resumen">
                {informe.resumen.map((r) => (
                  <li key={`${r.categoria}-${r.unidad}`}>
                    <span>{r.categoria}</span>
                    <span className="importar__cifra">
                      {r.filas} {r.filas === 1 ? "fila" : "filas"} · {formatoCantidad(r.cantidad)} {r.unidad}
                    </span>
                  </li>
                ))}
              </ul>
            </>
          )}
        </section>

        <div className="formulario__acciones">
          <button className="boton boton--ancho" type="button" onClick={importar}
            disabled={!informe || conErrores || informe.validas === 0 || estado !== "inicio"}>
            {estado === "importando" ? "Importando…"
              : informe && !conErrores ? `Importar ${informe.validas} ${informe.validas === 1 ? "registro" : "registros"}`
              : "Importar"}
          </button>
          <button className="boton boton--secundario" type="button" onClick={cerrar} disabled={estado === "importando"}>
            Cancelar
          </button>
        </div>
      </div>
    </Dialogo>
  );
}
