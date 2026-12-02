import { useCallback, useEffect, useState } from "react";
import { api } from "./api";
import { ConfirmarEliminar } from "./componentes/ConfirmarEliminar";
import { Dialogo } from "./componentes/Dialogo";
import { FormFactor } from "./componentes/FormFactor";
import { Icono } from "./componentes/Icono";
import { Marco } from "./componentes/Marco";
import { Paginacion } from "./componentes/Paginacion";
import { usePaginacion } from "./componentes/usePaginacion";
import { ALCANCES, formatoCantidad, formatoFechaCorta } from "./formato";
import type { Categoria, FactorEmision } from "./tipos";

type Filtro = "todos" | "propios" | "comunes";
type Vigencia = "vigentes" | "todas" | "vencidas";

// Región: "" = todas; GENERICO = solo los que aplican a cualquier región; otro valor = esa región.
const GENERICO = "*";
const FILTROS_VACIOS = { texto: "", categoria: "", region: "", vigencia: "vigentes" as Vigencia, origen: "todos" as Filtro };

const hoyIso = () => {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
};

// Sin tildes ni mayúsculas, para que «diesel» encuentre «Diésel».
const normalizar = (t: string) => t.normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLowerCase();

const FILTROS: { valor: Filtro; texto: string }[] = [
  { valor: "todos", texto: "Todos" },
  { valor: "propios", texto: "Propios" },
  { valor: "comunes", texto: "Catálogo común" },
];

const UNIDAD_VISIBLE: Record<string, string> = { kwh: "kWh", mwh: "MWh", gj: "GJ", m3: "m³", mmbtu: "MMBtu", usd: "USD" };
const unidadVisible = (u: string) => UNIDAD_VISIBLE[u.toLowerCase()] ?? u;

const vigencia = (f: FactorEmision) =>
  f.vigenteHasta
    ? `${formatoFechaCorta(f.vigenteDesde)} – ${formatoFechaCorta(f.vigenteHasta)}`
    : `Desde ${formatoFechaCorta(f.vigenteDesde)}`;

export default function Factores() {
  const [factores, setFactores] = useState<FactorEmision[]>([]);
  const [categorias, setCategorias] = useState<Categoria[]>([]);
  const [regiones, setRegiones] = useState<string[]>([]);
  const [filtros, setFiltros] = useState(FILTROS_VACIOS);
  const cambiar = (cambio: Partial<typeof FILTROS_VACIOS>) => setFiltros((f) => ({ ...f, ...cambio }));
  const [cargando, setCargando] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);
  const [panelAbierto, setPanelAbierto] = useState(false);
  const [editando, setEditando] = useState<FactorEmision | null>(null);
  const [porEliminar, setPorEliminar] = useState<FactorEmision | null>(null);
  const cerrarPanel = () => { setPanelAbierto(false); setEditando(null); };

  const cargar = useCallback(async () => {
    try {
      const [fs, cs, is] = await Promise.all([api.factores(), api.categorias(), api.instalaciones()]);
      setFactores(fs);
      setCategorias(cs);
      setRegiones([...new Set(is.map((i) => i.region).filter((r): r is string => !!r))].sort());
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudieron cargar los factores.");
    } finally {
      setCargando(false);
    }
  }, []);

  useEffect(() => {
    cargar();
  }, [cargar]);

  const propios = factores.filter((f) => f.propio).length;
  const regionesFactores = [...new Set(factores.map((f) => f.region).filter((x): x is string => !!x))].sort();
  const hoy = hoyIso();
  const buscado = normalizar(filtros.texto.trim());
  const visibles = factores.filter((f) => {
    if (filtros.origen !== "todos" && f.propio !== (filtros.origen === "propios")) return false;
    if (filtros.categoria && String(f.categoriaId) !== filtros.categoria) return false;
    if (filtros.region === GENERICO ? f.region !== null : filtros.region && f.region !== filtros.region) return false;
    const vigente = f.vigenteDesde <= hoy && (f.vigenteHasta === null || f.vigenteHasta >= hoy);
    const vencido = f.vigenteHasta !== null && f.vigenteHasta < hoy;
    if (filtros.vigencia === "vigentes" && !vigente) return false;
    if (filtros.vigencia === "vencidas" && !vencido) return false;
    if (buscado && !normalizar(`${f.descripcion} ${f.fuente} ${f.categoria}`).includes(buscado)) return false;
    return true;
  });
  const hayFiltros = JSON.stringify(filtros) !== JSON.stringify(FILTROS_VACIOS);
  // Un filtro nuevo vuelve a la primera página.
  const paginacion = usePaginacion(visibles, 25, JSON.stringify(filtros));

  return (
    <Marco>
    <div className="pagina">
      <header className="encabezado">
        <div>
          <h1 className="cabecera__titulo">Factores de emisión</h1>
          <p className="cabecera__texto">
            Los factores con que se calcula el inventario. Agrega los propios de tu organización, como el que informa
            tu proveedor eléctrico: al calcular tienen prioridad sobre el catálogo común.
          </p>
        </div>
        <div className="encabezado__acciones">
          <button className="boton" type="button" onClick={() => { setAviso(null); setPanelAbierto(true); }}
            disabled={categorias.length === 0}>
            <Icono nombre="mas" />
            Nuevo factor
          </button>
        </div>
      </header>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {aviso && <p className="mensaje mensaje--ok" role="status">{aviso}</p>}

      <section className="seccion" aria-labelledby="titulo-factores">
        <div className="seccion__barra">
          <h2 id="titulo-factores" className="seccion__titulo">
            Factores disponibles
            <span className="seccion__contador">{visibles.length}</span>
          </h2>
          <div className="tema" role="group" aria-label="Origen de los factores">
            {FILTROS.map((f) => (
              <button key={f.valor} type="button" className="tema__opcion" aria-pressed={filtros.origen === f.valor}
                onClick={() => cambiar({ origen: f.valor })}>
                {f.texto}{f.valor === "propios" && ` (${propios})`}
              </button>
            ))}
          </div>
        </div>

        <div className="historial__filtros factores__filtros" role="search" aria-label="Filtrar factores">
          <label className="campo factores__buscar">
            <span>Buscar</span>
            <input type="search" value={filtros.texto} onChange={(e) => cambiar({ texto: e.target.value })}
              placeholder="Descripción o fuente" />
          </label>
          <label className="campo factores__filtro">
            <span>Categoría</span>
            <select value={filtros.categoria} onChange={(e) => cambiar({ categoria: e.target.value })}>
              <option value="">Todas</option>
              {categorias.map((c) => <option key={c.id} value={c.id}>{c.nombre}</option>)}
            </select>
          </label>
          <label className="campo factores__filtro--corto">
            <span>Región</span>
            <select value={filtros.region} onChange={(e) => cambiar({ region: e.target.value })}>
              <option value="">Todas</option>
              <option value={GENERICO}>Sin región (generales)</option>
              {regionesFactores.map((x) => <option key={x} value={x}>{x}</option>)}
            </select>
          </label>
          <label className="campo factores__filtro--corto">
            <span>Vigencia</span>
            <select value={filtros.vigencia} onChange={(e) => cambiar({ vigencia: e.target.value as Vigencia })}>
              <option value="vigentes">Vigentes hoy</option>
              <option value="vencidas">Vencidos</option>
              <option value="todas">Todas</option>
            </select>
          </label>
          {hayFiltros && (
            <button className="boton boton--secundario" type="button" onClick={() => setFiltros(FILTROS_VACIOS)}>
              Limpiar filtros
            </button>
          )}
        </div>

        {cargando ? (
          <p className="vacio">Cargando factores…</p>
        ) : visibles.length === 0 ? (
          <div className="tarjeta vacio-accion">
            <p className="vacio">
              {propios === 0 && filtros.origen === "propios"
                ? "Tu organización todavía no tiene factores propios. Mientras tanto, el cálculo usa el catálogo común."
                : "Ningún factor coincide con los filtros."}
            </p>
            {propios === 0 && filtros.origen === "propios" ? (
              <button className="boton boton--secundario" type="button" onClick={() => setPanelAbierto(true)}>
                <Icono nombre="mas" />
                Agregar el primero
              </button>
            ) : hayFiltros && (
              <button className="boton boton--secundario" type="button" onClick={() => setFiltros(FILTROS_VACIOS)}>
                Limpiar filtros
              </button>
            )}
          </div>
        ) : (
          <>
          <div ref={paginacion.arriba} className="tabla__envoltorio tabla__envoltorio--paginada">
            <table className="tabla">
              <caption className="solo-lectores">Factores de emisión disponibles para tu organización</caption>
              <thead>
                <tr>
                  <th scope="col">Categoría</th>
                  <th scope="col">Factor</th>
                  <th scope="col">Región</th>
                  <th scope="col" className="tabla__num">kg CO₂e por unidad</th>
                  <th scope="col">Vigencia</th>
                  <th scope="col">Origen</th>
                  <th scope="col"><span className="solo-lectores">Acciones</span></th>
                </tr>
              </thead>
              <tbody>
                {paginacion.visibles.map((f) => (
                  <tr key={f.id} className={editando?.id === f.id ? "tabla__fila--editando" : undefined}>
                    <td>
                      <span className="categoria">
                        <span className="categoria__marca" style={{ background: ALCANCES[f.alcance].color }} />
                        <span>
                          {f.categoria}
                          <small className="categoria__alcance">{ALCANCES[f.alcance].nombre}</small>
                        </span>
                      </span>
                    </td>
                    <td>
                      {f.descripcion}
                      <small className="categoria__alcance">
                        {f.fuenteUrl
                          ? <a href={f.fuenteUrl} target="_blank" rel="noopener noreferrer">{f.fuente} ({f.fuenteAnio})</a>
                          : `${f.fuente} (${f.fuenteAnio})`}
                      </small>
                    </td>
                    <td>{f.region ?? "Todas"}</td>
                    <td className="tabla__num">
                      {formatoCantidad(f.kgCo2e)}
                      <small className="categoria__alcance">por {unidadVisible(f.unidad)}</small>
                    </td>
                    <td className="factores__vigencia">{vigencia(f)}</td>
                    <td className="factores__origen">
                      <span className={f.propio ? "estado estado--ok" : "estado"}>
                        {f.propio ? "Propio" : "Catálogo común"}
                      </span>
                    </td>
                    <td className="tabla__acciones">
                      {f.propio && (
                        <>
                          <button type="button" className="boton boton--chico boton--secundario"
                            aria-label={`Editar ${f.descripcion}`}
                            onClick={() => { setAviso(null); setEditando(f); }}>
                            Editar
                          </button>
                          <button type="button" className="boton boton--chico boton--secundario boton--peligro-suave"
                            aria-label={`Eliminar ${f.descripcion}`}
                            onClick={() => { setAviso(null); setPorEliminar(f); }}>
                            Eliminar
                          </button>
                        </>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Paginacion etiqueta="Páginas de factores" {...paginacion.props} />
          </>
        )}
        <p className="ayuda instalaciones__nota">
          Los factores del catálogo común son de solo lectura. Un factor propio nuevo no cambia los cálculos ya hechos:
          vuelve a calcular los períodos abiertos para aplicarlo. Un factor usado en un período cerrado no se puede
          editar ni eliminar.
        </p>
      </section>

      <Dialogo abierto={panelAbierto || editando !== null} onCerrar={cerrarPanel} variante="lateral"
        titulo={editando ? "Editar factor" : "Nuevo factor"}
        descripcion={editando
          ? "Los cálculos de períodos abiertos que usan este factor se anularán: tendrás que volver a calcular."
          : "Solo lo verá y usará tu organización. Al calcular, reemplaza al del catálogo común."}>
        <FormFactor
          key={editando ? `e-${editando.id}` : "nuevo"}
          categorias={categorias}
          regiones={regiones}
          factor={editando ?? undefined}
          onCancelar={cerrarPanel}
          onListo={(anulados) => {
            const editado = editando !== null;
            cerrarPanel();
            if (editado) {
              setAviso(anulados
                ? `Factor actualizado. ${anulados === 1 ? "1 cálculo quedó" : `${anulados} cálculos quedaron`} sin calcular: vuelve a calcular los períodos abiertos.`
                : "Factor actualizado. Vuelve a calcular los períodos abiertos para aplicarlo a sus registros.");
            } else {
              // Muestra el factor recién creado aunque no sea vigente hoy.
              setFiltros({ ...FILTROS_VACIOS, origen: "propios", vigencia: "todas" });
              setAviso("Factor agregado. Vuelve a calcular los períodos abiertos para aplicarlo a sus registros.");
            }
            cargar();
          }}
        />
      </Dialogo>

      <ConfirmarEliminar
        abierto={porEliminar !== null}
        titulo="Eliminar factor"
        textoBoton="Eliminar factor"
        onCerrar={() => setPorEliminar(null)}
        eliminar={async () => {
          if (!porEliminar) return;
          const { calculosAnulados } = await api.eliminarFactor(porEliminar.id);
          setPorEliminar(null);
          setAviso(calculosAnulados
            ? `Factor eliminado. ${calculosAnulados === 1 ? "1 registro quedó" : `${calculosAnulados} registros quedaron`} sin calcular: vuelve a calcular para usar otro factor.`
            : "Factor eliminado.");
          cargar();
        }}
      >
        {porEliminar && (
          <>
            <p>
              Se eliminará <strong>{porEliminar.descripcion}</strong>: {porEliminar.categoria},{" "}
              {formatoCantidad(porEliminar.kgCo2e)} kg CO₂e por {unidadVisible(porEliminar.unidad)}
              {porEliminar.region ? `, región ${porEliminar.region}` : ""}.
            </p>
            <p className="mensaje mensaje--aviso">
              Los registros de períodos abiertos calculados con este factor quedarán sin calcular. Al volver a
              calcular usarán el del catálogo común, si hay uno aplicable.
            </p>
          </>
        )}
      </ConfirmarEliminar>
    </div>
    </Marco>
  );
}
