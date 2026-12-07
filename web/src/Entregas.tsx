import { useCallback, useEffect, useRef, useState, type FormEvent } from "react";
import { api } from "./api";
import { guardarArchivo } from "./archivos";
import { Dialogo } from "./componentes/Dialogo";
import { FormInstalacion, FormProveedor } from "./componentes/FormulariosRegla";
import { Icono } from "./componentes/Icono";
import { Marco } from "./componentes/Marco";
import { Paginacion } from "./componentes/Paginacion";
import { DocumentoProbadoTarjeta } from "./componentes/ProbarFactura";
import { formatoFecha, formatoFechaHoraCorta } from "./formato";
import type {
  Categoria, ConexionHerramienta, DatosReglaInstalacion, DatosReglaProveedor, DocumentoRecibido, EntregaRecibida,
  EstadoDocumentoRecibido, FiltroEntregas, Instalacion, ListaEntregas, ResultadoPrueba,
} from "./tipos";
import { LOCALE, t, tj, tn } from "./i18n";

// Facturas recibidas (módulo panel-entregas de MAPA-facturas-automaticas.md): todo lo que llegó por las
// conexiones, qué pasó con cada factura y, para lo «por asignar», qué regla falta, con el formulario ya rellenado.

const mensajeDe = (e: unknown, defecto: string) => (e instanceof Error ? e.message : defecto);

export const ESTADO_DOCUMENTO: Record<EstadoDocumentoRecibido, { nombre: string; tono: string }> = {
  pendiente: { nombre: t("En cola"), tono: "" },
  procesado: { nombre: t("Registrada"), tono: "estado--ok" },
  por_asignar: { nombre: t("Por asignar"), tono: "estado--aviso" },
  rechazado: { nombre: t("Rechazada"), tono: "estado--alerta" },
  reemplazado: { nombre: t("Reemplazada"), tono: "" },
};

const ESTADO_ARCHIVO: Record<EntregaRecibida["estado"], { nombre: string; tono: string }> = {
  recibida: { nombre: t("Leído"), tono: "estado--ok" },
  sin_leer: { nombre: t("Guardado sin leer"), tono: "" },
  rechazada: { nombre: t("Archivo rechazado"), tono: "estado--alerta" },
};

// Filtros a la vista. Los demás (por asignar, rechazadas…) siguen disponibles por la dirección de la página.
const FILTROS: { valor: FiltroEntregas | null; nombre: string; clave: FiltroEntregas | "todas" }[] = [
  { valor: null, nombre: t("Todas"), clave: "todas" },
  { valor: "por_resolver", nombre: t("Por resolver"), clave: "por_resolver" },
  { valor: "procesado", nombre: t("Registradas"), clave: "procesado" },
  { valor: "en_cola", nombre: t("En cola"), clave: "en_cola" },
  { valor: "sin_leer", nombre: t("Sin leer (PDF)"), clave: "sin_leer" },
];
const FILTROS_VALIDOS: FiltroEntregas[] =
  ["por_resolver", "en_cola", "procesado", "por_asignar", "rechazado", "reemplazado", "sin_leer", "archivo_rechazado"];

// Motivos que se resuelven en el inventario (no con una regla).
const EN_INVENTARIO = new Set(["sin_periodo", "periodo_cerrado", "registro_aprobado", "documento_duplicado", "nota_sin_referencia",
  "nota_sin_coincidencia", "ajuste_negativo"]);

const tamanoLegible = (bytes: number) =>
  bytes < 1024 ? `${bytes} B` : bytes < 1024 * 1024 ? `${Math.round(bytes / 1024)} KB`
    : `${(bytes / 1024 / 1024).toLocaleString(LOCALE, { maximumFractionDigits: 1 })} MB`;

// Filtros iniciales desde la dirección: #/entregas?conexion=3&estado=por_resolver
function filtrosDeLaDireccion() {
  const q = new URLSearchParams(window.location.hash.split("?")[1] ?? "");
  const estado = q.get("estado") as FiltroEntregas | null;
  const conexion = Number(q.get("conexion"));
  return {
    estado: estado && FILTROS_VALIDOS.includes(estado) ? estado : null,
    conexion: Number.isInteger(conexion) && conexion > 0 ? conexion : null,
  };
}

function Documento({ d }: { d: DocumentoRecibido }) {
  const e = ESTADO_DOCUMENTO[d.estado];
  return (
    <div className="entregas__documento">
      <div className="entregas__documento-cabecera">
        <code>{d.clave}</code>
        <span className={`estado ${e.tono}`}>{e.nombre}</span>
      </div>
      {d.estado === "procesado" && d.resultado && <p className="entregas__detalle">{d.resultado}</p>}
      {d.motivos.map((m, i) => <p key={i} className="entregas__detalle">{m.mensaje}</p>)}
    </div>
  );
}

// Detalle de una entrega: estado de cada factura y lo que pasaría con las reglas actuales.
function DetalleEntrega({ entrega, onCrearProveedor, onCrearInstalacion, version }: {
  entrega: EntregaRecibida;
  onCrearProveedor: (d: Partial<DatosReglaProveedor>) => void;
  onCrearInstalacion: (d: Partial<DatosReglaInstalacion>) => void;
  version: number;
}) {
  const [prueba, setPrueba] = useState<ResultadoPrueba | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [descargando, setDescargando] = useState(false);
  const porResolver = entrega.documentos.some((d) => d.estado === "por_asignar" || d.estado === "rechazado");

  useEffect(() => {
    if (entrega.estado === "sin_leer") return;
    let vigente = true;
    api.diagnosticoEntrega(entrega.id)
      .then((r) => { if (vigente) { setPrueba(r); setError(null); } })
      .catch((e) => { if (vigente) setError(mensajeDe(e, t("No se pudo revisar la factura."))); });
    return () => { vigente = false; };
  }, [entrega.id, entrega.estado, version]);

  async function descargar() {
    setDescargando(true);
    try {
      const { archivo, nombre } = await api.descargarEntrega(entrega.id, entrega.archivo);
      guardarArchivo(archivo, nombre);
    } catch (e) {
      setError(mensajeDe(e, t("No se pudo descargar el archivo.")));
    } finally {
      setDescargando(false);
    }
  }

  const enInventario = entrega.documentos.flatMap((d) => d.motivos).some((m) => EN_INVENTARIO.has(m.codigo));

  return (
    <div className="entregas__panel">
      <dl className="entregas__datos">
        <div><dt>{t("Archivo")}</dt><dd>{entrega.archivo}</dd></div>
        <div><dt>{t("Conexión")}</dt><dd>{entrega.conexion}</dd></div>
        <div><dt>{t("Recibido")}</dt><dd>{formatoFechaHoraCorta(entrega.recibidaEn)}</dd></div>
        <div><dt>{t("Tamaño")}</dt><dd>{tamanoLegible(entrega.tamano)}</dd></div>
      </dl>
      <div>
        <button type="button" className="boton boton--chico boton--secundario" onClick={descargar} disabled={descargando}>
          <Icono nombre="descarga" />
          {descargando ? t("Descargando…") : t("Descargar el original")}
        </button>
      </div>

      {entrega.estado === "sin_leer" && (
        <p className="mensaje mensaje--aviso">
          {t("El archivo quedó guardado, pero Huella todavía no lee este formato (por ahora solo el XML de la factura electrónica). Pide a la herramienta que envíe el XML.")}
        </p>
      )}
      {entrega.estado === "rechazada" && (
        <div className="mensaje mensaje--error">
          <p>{t("El archivo no es una factura electrónica válida. Hay que corregirlo en la fuente y volver a enviarlo:")}</p>
          <ul>{entrega.errores.map((e, i) => <li key={i}>{e.indice !== null && t("Documento {n}: ", { n: e.indice + 1 })}{e.mensaje}</li>)}</ul>
        </div>
      )}

      {entrega.documentos.length > 0 && (
        <section aria-labelledby="ent-estado">
          <h3 id="ent-estado" className="entregas__subtitulo">{t("Qué pasó con cada factura")}</h3>
          {entrega.documentos.map((d) => (
            <div key={d.id} className="entregas__estado-doc">
              <Documento d={d} />
              {d.registros.length > 0 && (
                <p className="entregas__detalle">
                  {tj(d.registros.length === 1 ? "Registro N.º {numeros} en el {inventario}" : "Registros N.º {numeros} en el {inventario}", {
                    numeros: d.registros.join(", "), inventario: <a href="#/inventario">{t("inventario")}</a>,
                  })}
                  {" · "}{t("emitida el {fecha}", { fecha: formatoFecha(d.fechaEmision) })}
                </p>
              )}
            </div>
          ))}
          {enInventario && (
            <p className="ayuda">
              {tj("Esto se resuelve en el {inventario} (crear o reabrir el período, devolver el registro a borrador o ajustarlo a mano). Después usa «Reprocesar».", {
                inventario: <a href="#/inventario">{t("inventario")}</a>,
              })}
            </p>
          )}
        </section>
      )}

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {prueba && prueba.documentos.length > 0 && (
        <section aria-labelledby="ent-prueba" className="probar__resultado">
          <div>
            <h3 id="ent-prueba" className="entregas__subtitulo">{t("Con las reglas actuales")}</h3>
            <p className="ayuda">
              {porResolver
                ? t("Lo que falta para registrarla. Al crear la regla, las facturas por asignar se vuelven a procesar solas.")
                : t("Lo que se registraría hoy con las reglas de facturas. No cambia nada.")}
            </p>
          </div>
          {prueba.documentos.map((d) => (
            <DocumentoProbadoTarjeta key={d.indice} documento={d}
              crearReglaProveedor={onCrearProveedor} crearReglaInstalacion={onCrearInstalacion} />
          ))}
        </section>
      )}
    </div>
  );
}

type Panel =
  | { tipo: "cerrado" }
  | { tipo: "detalle"; entrega: EntregaRecibida }
  | { tipo: "proveedor"; entrega: EntregaRecibida; inicial: Partial<DatosReglaProveedor> }
  | { tipo: "instalacion"; entrega: EntregaRecibida; inicial: Partial<DatosReglaInstalacion> };

export default function Entregas() {
  const inicial = useRef(filtrosDeLaDireccion()).current;
  const [estado, setEstado] = useState<FiltroEntregas | null>(inicial.estado);
  const [conexion, setConexion] = useState<number | null>(inicial.conexion);
  const [texto, setTexto] = useState("");
  const [buscar, setBuscar] = useState("");
  const [pagina, setPagina] = useState(1);
  const [tamano, setTamano] = useState(25);
  const [datos, setDatos] = useState<ListaEntregas | null>(null);
  const [conexiones, setConexiones] = useState<ConexionHerramienta[]>([]);
  const [categorias, setCategorias] = useState<Categoria[]>([]);
  const [instalaciones, setInstalaciones] = useState<Instalacion[]>([]);
  const [cargando, setCargando] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);
  const [panel, setPanel] = useState<Panel>({ tipo: "cerrado" });
  const [version, setVersion] = useState(0);
  const [reprocesando, setReprocesando] = useState(false);

  const cargar = useCallback(async () => {
    setCargando(true);
    try {
      const r = await api.entregas({ conexion, estado, buscar, pagina, tamano });
      setDatos(r);
      setError(null);
      // El detalle abierto toma los datos nuevos (p. ej. la factura ya quedó registrada).
      setPanel((p) => {
        if (p.tipo === "cerrado") return p;
        const nueva = r.entregas.find((e) => e.id === p.entrega.id);
        return nueva ? { ...p, entrega: nueva } : p;
      });
    } catch (e) {
      setError(mensajeDe(e, t("No se pudieron cargar las facturas recibidas.")));
    } finally {
      setCargando(false);
    }
  }, [conexion, estado, buscar, pagina, tamano]);

  useEffect(() => { cargar(); }, [cargar]);

  useEffect(() => {
    Promise.all([api.conexiones(), api.categorias(), api.instalaciones()])
      .then(([c, cat, i]) => { setConexiones(c); setCategorias(cat); setInstalaciones(i); })
      .catch((e) => setError(mensajeDe(e, t("No se pudieron cargar las conexiones."))));
  }, []);

  // Mientras hay facturas en cola se consulta seguido, para verlas pasar a «Registrada».
  const enCola = datos?.resumen.en_cola ?? 0;
  useEffect(() => {
    if (enCola === 0) return;
    const reloj = setInterval(cargar, 3000);
    return () => clearInterval(reloj);
  }, [enCola, cargar]);

  // La dirección refleja los filtros, para poder compartirla o volver a ella.
  useEffect(() => {
    const q = new URLSearchParams();
    if (conexion) q.set("conexion", String(conexion));
    if (estado) q.set("estado", estado);
    const hash = `#/entregas${q.size ? `?${q}` : ""}`;
    if (window.location.hash !== hash) window.history.replaceState(null, "", hash);
  }, [conexion, estado]);

  function filtrar(e: FormEvent) {
    e.preventDefault();
    setPagina(1);
    setBuscar(texto);
  }

  async function reprocesar() {
    setReprocesando(true);
    setAviso(null);
    try {
      const r = await api.reprocesarFacturas();
      setAviso(r.reintentados === 0 ? t("No había facturas por reprocesar.")
        : tn(r.reintentados, "1 factura vuelve a procesarse.", "{n} facturas vuelven a procesarse."));
      await cargar();
    } catch (e) {
      setError(mensajeDe(e, t("No se pudo reprocesar.")));
    } finally {
      setReprocesando(false);
    }
  }

  // Al guardar una regla, la API vuelve a poner en cola lo por asignar: se recarga y el diagnóstico se repite.
  function reglaGuardada(entrega: EntregaRecibida, texto: string) {
    setAviso(`${texto} ${t("Las facturas por asignar se vuelven a procesar.")}`);
    setPanel({ tipo: "detalle", entrega });
    setVersion((v) => v + 1);
    cargar();
  }

  const resumen = datos?.resumen;
  const porResolver = resumen?.por_resolver ?? 0;
  const titulo = panel.tipo === "detalle" ? t("Entrega N.º {n}", { n: panel.entrega.id })
    : panel.tipo === "proveedor" ? t("Nueva regla de proveedor")
    : panel.tipo === "instalacion" ? t("Nueva regla de instalación") : "";

  return (
    <Marco>
    <div className="pagina">
      <header className="encabezado">
        <div>
          <h1 className="cabecera__titulo">{t("Facturas recibidas")}</h1>
          <p className="cabecera__texto">
            {tj("Todo lo que llegó por las {conexiones} y qué pasó con cada factura. Lo que queda «por asignar» se resuelve con una {regla}.", {
              conexiones: <a href="#/conexiones">{t("conexiones")}</a>, regla: <a href="#/reglas">{t("regla de facturas")}</a>,
            })}
          </p>
        </div>
        <div className="encabezado__acciones">
          {porResolver > 0 && (
            <button className="boton boton--secundario" type="button" onClick={reprocesar} disabled={reprocesando}>
              {reprocesando ? t("Reprocesando…") : t("Reprocesar")}
            </button>
          )}
          <button className="boton boton--secundario" type="button" onClick={cargar} disabled={cargando}>
            {cargando ? t("Actualizando…") : t("Actualizar")}
          </button>
        </div>
      </header>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {aviso && <p className="mensaje mensaje--ok" role="status">{aviso}</p>}

      {resumen && resumen.todas > 0 && porResolver > 0 && estado !== "por_resolver" && (
        <p className="mensaje mensaje--aviso">
          {tn(porResolver, "1 entrega necesita tu atención.", "{n} entregas necesitan tu atención.")}{" "}
          <button type="button" className="boton-enlace" onClick={() => { setEstado("por_resolver"); setPagina(1); }}>
            {t("Ver solo lo por resolver")}
          </button>
        </p>
      )}

      <section className="seccion" aria-labelledby="titulo-entregas">
        <h2 id="titulo-entregas" className="solo-lectores">{t("Entregas")}</h2>
        <form className="historial__filtros" onSubmit={filtrar} aria-label={t("Filtrar facturas recibidas")}>
          <label className="campo entregas__filtro-conexion">
            <span>{t("Conexión")}</span>
            <select value={conexion ?? ""} onChange={(e) => { setConexion(e.target.value ? Number(e.target.value) : null); setPagina(1); }}>
              <option value="">{t("Todas")}</option>
              {conexiones.map((c) => <option key={c.id} value={c.id}>{c.nombre}</option>)}
            </select>
          </label>
          <label className="campo entregas__filtro-texto">
            <span>{t("Buscar")}</span>
            <input type="search" value={texto} onChange={(e) => setTexto(e.target.value)}
              placeholder={t("Folio, RUT/tipo/folio o archivo")} />
          </label>
          <button className="boton boton--secundario" type="submit">{t("Buscar")}</button>
        </form>

        <div className="segmentado filtro-estado" role="group" aria-label={t("Filtrar por estado")}>
          {FILTROS.map((f) => (
            <button key={f.clave} type="button" aria-pressed={estado === f.valor}
              className={`boton boton--chico ${estado === f.valor ? "" : "boton--secundario"}`}
              onClick={() => { setEstado(f.valor); setPagina(1); }}>
              {f.nombre}
              {resumen && <span className="filtro-estado__cuenta">{resumen[f.clave].toLocaleString(LOCALE)}</span>}
            </button>
          ))}
          {estado && !FILTROS.some((f) => f.valor === estado) && (
            <button type="button" aria-pressed className="boton boton--chico">
              {estado.replaceAll("_", " ")}
              {resumen && <span className="filtro-estado__cuenta">{resumen[estado]}</span>}
            </button>
          )}
        </div>

        {!datos ? (
          <p className="vacio">{t("Cargando facturas recibidas…")}</p>
        ) : datos.entregas.length === 0 ? (
          <div className="tarjeta vacio-accion">
            <p className="vacio">
              {datos.resumen.todas === 0 && !buscar
                ? t("Todavía no llega ninguna factura. Conecta una herramienta en «Conexiones» y usa los ejemplos de envío.")
                : t("No hay entregas con esos filtros.")}
            </p>
            {datos.resumen.todas === 0 && !buscar && (
              <a className="boton boton--secundario" href="#/conexiones">{t("Ir a Conexiones")}</a>
            )}
          </div>
        ) : (
          <>
            <div className="tabla__envoltorio">
              <table className="tabla">
                <caption className="solo-lectores">{t("Entregas recibidas, de la más reciente a la más antigua")}</caption>
                <thead>
                  <tr>
                    <th scope="col">{t("Recibida")}</th>
                    <th scope="col">{t("Conexión")}</th>
                    <th scope="col">{t("Archivo")}</th>
                    <th scope="col">{t("Facturas")}</th>
                    <th scope="col"><span className="solo-lectores">{t("Acciones")}</span></th>
                  </tr>
                </thead>
                <tbody>
                  {datos.entregas.map((e) => {
                    const resolver = e.documentos.some((d) => d.estado === "por_asignar" || d.estado === "rechazado");
                    return (
                      <tr key={e.id}>
                        <td className="historial__fecha">{formatoFechaHoraCorta(e.recibidaEn)}</td>
                        <td>{e.conexion}</td>
                        <td>
                          <span className="entregas__archivo">{e.archivo}</span>
                          {e.estado !== "recibida" && (
                            <span className={`estado ${ESTADO_ARCHIVO[e.estado].tono}`}>{ESTADO_ARCHIVO[e.estado].nombre}</span>
                          )}
                        </td>
                        <td>
                          {e.documentos.length === 0
                            ? <span className="entregas__detalle">{e.errores[0]?.mensaje ?? t("Sin facturas leídas.")}</span>
                            : e.documentos.map((d) => <Documento key={d.id} d={d} />)}
                        </td>
                        <td className="tabla__acciones">
                          <button type="button" className={`boton boton--chico ${resolver ? "" : "boton--secundario"}`}
                            aria-label={resolver
                              ? t("Resolver la entrega {n} ({archivo})", { n: e.id, archivo: e.archivo })
                              : t("Ver la entrega {n} ({archivo})", { n: e.id, archivo: e.archivo })}
                            onClick={() => { setAviso(null); setPanel({ tipo: "detalle", entrega: e }); }}>
                            {resolver ? t("Resolver") : t("Ver")}
                          </button>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
            <Paginacion pagina={datos.pagina} tamano={datos.tamano} total={datos.total} cargando={cargando}
              etiqueta={t("Páginas de facturas recibidas")} onPagina={setPagina}
              onTamano={(n) => { setTamano(n); setPagina(1); }} />
          </>
        )}
      </section>

      <Dialogo abierto={panel.tipo !== "cerrado"} titulo={titulo} variante="lateral"
        onCerrar={() => panel.tipo === "cerrado" ? undefined
          : panel.tipo === "detalle" ? setPanel({ tipo: "cerrado" }) : setPanel({ tipo: "detalle", entrega: panel.entrega })}
        descripcion={panel.tipo === "detalle" ? t("Estado de cada factura del archivo y lo que falta para registrarla.") : undefined}>
        {panel.tipo === "detalle" && (
          <DetalleEntrega entrega={panel.entrega} version={version}
            onCrearProveedor={(i) => setPanel({ tipo: "proveedor", entrega: panel.entrega, inicial: i })}
            onCrearInstalacion={(i) => setPanel({ tipo: "instalacion", entrega: panel.entrega, inicial: i })} />
        )}
        {panel.tipo === "proveedor" && (
          <FormProveedor inicial={panel.inicial} categorias={categorias} instalaciones={instalaciones}
            onCancelar={() => setPanel({ tipo: "detalle", entrega: panel.entrega })}
            onListo={(texto) => reglaGuardada(panel.entrega, texto)} />
        )}
        {panel.tipo === "instalacion" && (
          <FormInstalacion inicial={panel.inicial} instalaciones={instalaciones}
            onCancelar={() => setPanel({ tipo: "detalle", entrega: panel.entrega })}
            onListo={(texto) => reglaGuardada(panel.entrega, texto)} />
        )}
      </Dialogo>
    </div>
    </Marco>
  );
}
