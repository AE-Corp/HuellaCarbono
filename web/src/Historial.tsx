import { useCallback, useEffect, useRef, useState, type FormEvent } from "react";
import { api } from "./api";
import { Marco } from "./componentes/Marco";
import { Paginacion } from "./componentes/Paginacion";
import { formatoFechaHoraCorta, isoDesdeFechaCorta, mascaraFechaCorta } from "./formato";
import type { EntidadAuditada, EntradaAuditoria, FiltroAuditoria } from "./tipos";

const ENTIDADES: Record<EntidadAuditada, string> = {
  registro_actividad: "Registro de actividad",
  instalacion: "Instalación",
  usuario: "Usuario",
  periodo: "Período",
  factor: "Factor de emisión",
  organizacion: "Organización",
  conexion: "Conexión",
  regla_proveedor: "Regla de proveedor",
  regla_instalacion: "Regla de instalación",
  meta_reduccion: "Meta de reducción",
  evidencia: "Evidencia",
};

const ACCIONES: Record<string, string> = {
  crear: "Creación",
  editar: "Edición",
  restablecer_clave: "Restablecer clave",
  revisar: "Revisión",
  aprobar: "Aprobación",
  devolver: "Rechazo",
  bloquear: "Cierre",
  reabrir: "Reapertura",
  eliminar: "Eliminación",
  calcular: "Cálculo",
  rotar: "Llave rotada",
  revocar: "Revocación",
  sincronizar: "Sincronización solicitada",
};

const CAMPOS: Record<string, string> = {
  instalacion_id: "Instalación",
  categoria_id: "Categoría",
  proveedor_id: "Proveedor",
  fecha_inicio: "Desde",
  fecha_fin: "Hasta",
  cantidad: "Cantidad",
  unidad: "Unidad",
  referencia_doc: "Documento",
  estado: "Estado",
  nombre: "Nombre",
  logo: "Logo",
  tipo: "Tipo",
  pais: "País",
  region: "Región",
  rol: "Rol",
  activo: "Activo",
  email: "Correo",
  anio: "Año",
  bloqueado: "Cerrado",
  descripcion: "Descripción",
  kg_co2e: "kg CO₂e por unidad",
  emision_kg_co2e: "Emisión (kg CO₂e)",
  vigente_desde: "Vigente desde",
  vigente_hasta: "Vigente hasta",
  fuente: "Fuente",
  fuente_anio: "Año de la fuente",
  motivo: "Motivo",
  registros: "Registros",
  sin_calcular: "Sin calcular",
  sin_factor: "Sin factor aplicable",
  calculados: "Calculados",
  errores: "Con error",
  total_tco2e: "Total (tCO₂e)",
  prefijo: "Inicio de la llave",
  rut_emisor: "RUT del proveedor",
  item_contiene: "Ítem contiene",
  campo: "Se reconoce por",
  valor: "Valor",
  activa: "Activa",
  anio_base: "Año base",
  anio_objetivo: "Año objetivo",
  porcentaje: "Reducción (%)",
  alcance: "Alcance",
  registro_id: "Registro",
  nombre_archivo: "Archivo",
  tipo_contenido: "Tipo de archivo",
  tamano: "Tamaño (bytes)",
  hash_sha256: "Huella SHA-256",
};

// Campos que no aportan al leer el historial (se repiten en cada fila o son internos).
const OCULTOS = new Set(["id", "creado_por", "creado_en", "periodo_id"]);

const texto = (v: unknown) =>
  v === null || v === undefined || v === "" ? "—"
  : typeof v === "boolean" ? (v ? "Sí" : "No")
  : typeof v === "object" ? JSON.stringify(v)
  : String(v);

type Cambio = { campo: string; antes?: string; despues?: string };

// En una edición muestra solo los campos que cambiaron; en una creación, los valores iniciales.
function cambiosDe(e: EntradaAuditoria): Cambio[] {
  const antes = e.antes ?? {};
  const despues = e.despues ?? {};
  const claves = [...new Set([...Object.keys(antes), ...Object.keys(despues)])].filter((k) => !OCULTOS.has(k));
  return claves
    .filter((k) => JSON.stringify(antes[k]) !== JSON.stringify(despues[k]))
    .map((k) => ({
      campo: CAMPOS[k] ?? k,
      antes: e.antes && k in antes ? texto(antes[k]) : undefined,
      despues: e.despues && k in despues ? texto(despues[k]) : undefined,
    }));
}

// Lista campo → valor. En una edición, el valor anterior va tachado y luego el nuevo;
// en una creación solo el valor inicial; en una eliminación solo el valor que tenía.
function Cambios({ entrada }: { entrada: EntradaAuditoria }) {
  const cambios = cambiosDe(entrada);
  if (cambios.length === 0) return <span className="historial__sin-detalle">Sin detalle</span>;
  return (
    <dl className="historial__cambios">
      {cambios.map((c) => (
        <div key={c.campo} className="historial__cambio">
          <dt>{c.campo}</dt>
          <dd>
            {c.antes !== undefined && c.despues !== undefined ? (
              <>
                <del>{c.antes}</del>
                <span className="historial__flecha" aria-hidden="true">→</span>
                <span className="solo-lectores"> cambió a </span>
                <ins>{c.despues}</ins>
              </>
            ) : (
              <span>{c.despues ?? c.antes}</span>
            )}
          </dd>
        </div>
      ))}
    </dl>
  );
}

// Color de la etiqueta según el tipo de acción (además del texto, que siempre se muestra).
const TONO_ACCION: Record<string, string> = {
  crear: "estado--ok",
  eliminar: "estado--alerta",
  bloquear: "estado--alerta",
  reabrir: "estado--aviso",
  revisar: "estado--aviso",
  aprobar: "estado--ok",
  devolver: "estado--alerta",
  revocar: "estado--alerta",
  rotar: "estado--aviso",
};

const TAMANO_INICIAL = 25;

const mensajeDe = (e: unknown, defecto: string) => (e instanceof Error ? e.message : defecto);

export default function Historial() {
  const [borrador, setBorrador] = useState<FiltroAuditoria>({ entidad: "", id: "", desde: "", hasta: "" });
  const [filtro, setFiltro] = useState<FiltroAuditoria>(borrador);
  const [lista, setLista] = useState<EntradaAuditoria[]>([]);
  const [pagina, setPagina] = useState(1);
  const [tamano, setTamano] = useState(TAMANO_INICIAL);
  const [total, setTotal] = useState(0);
  const arribaDeLaTabla = useRef<HTMLDivElement>(null);
  const [cargando, setCargando] = useState(true);
  const [error, setError] = useState<string | null>(null);
  // Fechas del filtro tal como se escriben (dd/mm/aa); al filtrar se convierten a ISO para la API.
  const [textoDesde, setTextoDesde] = useState("");
  const [textoHasta, setTextoHasta] = useState("");
  const [errorFecha, setErrorFecha] = useState<string | null>(null);
  // Filas con el detalle de campos desplegado.
  const [abiertas, setAbiertas] = useState<Set<number>>(new Set());
  const alternar = (id: number) =>
    setAbiertas((a) => {
      const nuevas = new Set(a);
      if (nuevas.has(id)) nuevas.delete(id);
      else nuevas.add(id);
      return nuevas;
    });

  const cargar = useCallback(async (f: FiltroAuditoria, p: number, t: number) => {
    setCargando(true);
    try {
      const res = await api.auditoria(f, p, t);
      // Si entre tanto se borraron entradas y la página quedó fuera de rango, se va a la última.
      const ultima = Math.max(1, Math.ceil(res.total / res.tamano));
      if (res.elementos.length === 0 && res.pagina > ultima) {
        await cargar(f, ultima, t);
        return;
      }
      setLista(res.elementos);
      setPagina(res.pagina);
      setTotal(res.total);
      setAbiertas(new Set());
      setError(null);
    } catch (e) {
      setError(mensajeDe(e, "No se pudo cargar el historial."));
    } finally {
      setCargando(false);
    }
  }, []);

  // Un filtro nuevo o un cambio de filas por página vuelven a la primera página.
  useEffect(() => {
    cargar(filtro, 1, tamano);
  }, [cargar, filtro, tamano]);

  async function irAPagina(p: number) {
    await cargar(filtro, p, tamano);
    // La página nueva empieza arriba de la tabla (los controles quedan abajo).
    arribaDeLaTabla.current?.scrollIntoView({ block: "start", behavior: "smooth" });
  }

  function filtrar(e: FormEvent) {
    e.preventDefault();
    const desde = textoDesde ? isoDesdeFechaCorta(textoDesde) : "";
    const hasta = textoHasta ? isoDesdeFechaCorta(textoHasta) : "";
    if (desde === null || hasta === null) {
      setErrorFecha(`La fecha ${desde === null ? "«Desde»" : "«Hasta»"} no es válida. Escríbela como dd/mm/aa, por ejemplo 01/12/26.`);
      return;
    }
    if (desde && hasta && desde > hasta) {
      setErrorFecha("La fecha «Desde» debe ser anterior o igual a «Hasta».");
      return;
    }
    setErrorFecha(null);
    setFiltro({ ...borrador, desde, hasta });
  }

  function limpiar() {
    const vacio = { entidad: "", id: "", desde: "", hasta: "" } as FiltroAuditoria;
    setBorrador(vacio);
    setFiltro(vacio);
    setTextoDesde("");
    setTextoHasta("");
    setErrorFecha(null);
  }

  return (
    <Marco>
    <div className="pagina">
      <header className="encabezado">
        <div>
          <h1 className="cabecera__titulo">Historial de cambios</h1>
          <p className="cabecera__texto">
            Quién cambió qué y cuándo en el inventario, las instalaciones y los usuarios de tu organización.
          </p>
        </div>
      </header>

      <form className="historial__filtros" onSubmit={filtrar} aria-label="Filtrar historial">
        <label className="campo historial__filtro--tipo">
          <span>Tipo</span>
          <select value={borrador.entidad}
            onChange={(e) => setBorrador({ ...borrador, entidad: e.target.value as FiltroAuditoria["entidad"] })}>
            <option value="">Todos</option>
            {(Object.keys(ENTIDADES) as EntidadAuditada[]).map((k) => (
              <option key={k} value={k}>{ENTIDADES[k]}</option>
            ))}
          </select>
        </label>
        <label className="campo historial__filtro--numero">
          <span>N.º</span>
          <input maxLength={12} inputMode="numeric" pattern="[0-9]*" value={borrador.id}
            onChange={(e) => setBorrador({ ...borrador, id: e.target.value })} />
        </label>
        <label className="campo historial__filtro--fecha">
          <span>Desde</span>
          <input inputMode="numeric" placeholder="dd/mm/aa" maxLength={8} value={textoDesde}
            aria-invalid={errorFecha !== null && textoDesde !== "" && isoDesdeFechaCorta(textoDesde) === null}
            aria-describedby={errorFecha ? "historial-error-fecha" : undefined}
            onChange={(e) => setTextoDesde(mascaraFechaCorta(e.target.value))} />
        </label>
        <label className="campo historial__filtro--fecha">
          <span>Hasta</span>
          <input inputMode="numeric" placeholder="dd/mm/aa" maxLength={8} value={textoHasta}
            aria-invalid={errorFecha !== null && textoHasta !== "" && isoDesdeFechaCorta(textoHasta) === null}
            aria-describedby={errorFecha ? "historial-error-fecha" : undefined}
            onChange={(e) => setTextoHasta(mascaraFechaCorta(e.target.value))} />
        </label>
        <button className="boton" type="submit">Filtrar</button>
        <button className="boton boton--secundario" type="button" onClick={limpiar}>Limpiar</button>
        {errorFecha && (
          <p id="historial-error-fecha" className="mensaje mensaje--error historial__error-fecha" role="alert">{errorFecha}</p>
        )}
      </form>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}

      {cargando && lista.length === 0 ? (
        <p className="vacio">Cargando historial…</p>
      ) : lista.length === 0 ? (
        <p className="vacio">No hay cambios registrados con esos filtros.</p>
      ) : (
        <div ref={arribaDeLaTabla} className="tabla__envoltorio historial__envoltorio" aria-busy={cargando}>
          <table className="tabla historial__tabla">
            <caption className="solo-lectores">Historial de cambios, del más reciente al más antiguo</caption>
            <thead>
              <tr>
                <th scope="col">Cuándo</th>
                <th scope="col">Dónde</th>
                <th scope="col">Cambios</th>
              </tr>
            </thead>
            <tbody>
              {lista.map((e) => {
                const [dia, hora] = formatoFechaHoraCorta(e.fecha).split(" ");
                const abierta = abiertas.has(e.id);
                const conDetalle = cambiosDe(e).length > 0;
                return (
                  <tr key={e.id}>
                    <td className="historial__cuando">
                      {dia}
                      <small>{hora}</small>
                    </td>
                    <td className="historial__donde">
                      {ENTIDADES[e.entidad] ?? e.entidad}
                      <small>N.º {e.entidadId}</small>
                    </td>
                    <td className="historial__que">
                      <div className="historial__resumen">
                        <span className={`estado ${TONO_ACCION[e.accion] ?? ""}`}>{ACCIONES[e.accion] ?? e.accion}</span>
                        <span className="historial__quien" title={e.usuario.email}>
                          por {e.usuario.nombre || e.usuario.email}
                        </span>
                        {conDetalle && (
                          <button type="button" className="historial__ver" aria-expanded={abierta}
                            aria-controls={`detalle-${e.id}`} onClick={() => alternar(e.id)}>
                            {abierta ? "Ocultar detalles" : "Ver detalles"}
                            <span className="historial__chevron" aria-hidden="true" />
                          </button>
                        )}
                      </div>
                      {conDetalle && (
                        <div id={`detalle-${e.id}`} className="historial__detalle" hidden={!abierta}>
                          <Cambios entrada={e} />
                        </div>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {total > 0 && (
        <Paginacion etiqueta="Páginas del historial" pagina={pagina} tamano={tamano} total={total}
          cargando={cargando} onPagina={irAPagina} onTamano={setTamano} />
      )}
    </div>
    </Marco>
  );
}
