import { useEffect, useMemo, useState } from "react";
import { ESTADOS_REGISTRO, formatoKg } from "./formato";
import { api, ErrorApi, type FormatoExportacion } from "./api";
import { guardarArchivo } from "./archivos";
import { Banda } from "./componentes/Banda";
import { FormRegistro } from "./componentes/FormRegistro";
import { NuevoPeriodo } from "./componentes/NuevoPeriodo";
import { CierrePeriodo } from "./componentes/CierrePeriodo";
import { Dialogo } from "./componentes/Dialogo";
import { DevolverRegistro } from "./componentes/DevolverRegistro";
import { EliminarRegistro } from "./componentes/EliminarRegistro";
import { EvidenciasRegistro } from "./componentes/EvidenciasRegistro";
import { Icono } from "./componentes/Icono";
import { Marco } from "./componentes/Marco";
import { ImportarRegistros } from "./componentes/ImportarRegistros";
import { seleccionable, TablaRegistros } from "./componentes/TablaRegistros";
import { TrazabilidadRegistro } from "./componentes/TrazabilidadRegistro";
import { useSesion } from "./sesion";
import type {
  Categoria, EstadoRegistro, Instalacion, Periodo, Registro, ResultadoCalculo, Resumen,
} from "./tipos";

function mensajeError(e: unknown): string {
  if (e instanceof ErrorApi && e.estado === 0) {
    return "No se pudo conectar con la API. Inicia la API con «dotnet run --project src/HuellaCarbono.Api» y recarga la página.";
  }
  return e instanceof Error ? e.message : "Ocurrió un error inesperado.";
}

export default function Inventario() {
  const { usuario } = useSesion();
  // Administradores y analistas escriben; el revisor cambia el estado de los registros; el auditor solo consulta.
  const puedeEscribir = usuario?.rol === "admin" || usuario?.rol === "analista";
  const puedeRevisar = usuario?.rol === "revisor";
  const esAdmin = usuario?.rol === "admin";
  const [periodos, setPeriodos] = useState<Periodo[]>([]);
  const [periodoId, setPeriodoId] = useState<number | null>(null);
  const [instalaciones, setInstalaciones] = useState<Instalacion[]>([]);
  const [categorias, setCategorias] = useState<Categoria[]>([]);
  const [registros, setRegistros] = useState<Registro[]>([]);
  const [resumen, setResumen] = useState<Resumen | null>(null);
  const [ultimoCalculo, setUltimoCalculo] = useState<ResultadoCalculo | null>(null);
  const [cargando, setCargando] = useState(true);
  const [calculando, setCalculando] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [version, setVersion] = useState(0);
  const [editando, setEditando] = useState<Registro | null>(null);
  // Panel lateral con el formulario: se abre para crear o editar un registro.
  const [panelAbierto, setPanelAbierto] = useState(false);
  const [porEliminar, setPorEliminar] = useState<Registro | null>(null);
  const [avisoEdicion, setAvisoEdicion] = useState<string | null>(null);
  const [exportando, setExportando] = useState<FormatoExportacion | null>(null);
  const [importarAbierto, setImportarAbierto] = useState(false);
  // Filtro de la tabla por estado de revisión ("todos" muestra todo).
  const [filtroEstado, setFiltroEstado] = useState<EstadoRegistro | "todos">("todos");
  const [cambiandoId, setCambiandoId] = useState<number | null>(null);
  const [porDevolver, setPorDevolver] = useState<Registro | null>(null);
  const [verOrigen, setVerOrigen] = useState<Registro | null>(null);
  const [verEvidencias, setVerEvidencias] = useState<Registro | null>(null);
  // Selección múltiple del revisor (ids). Se vacía al cambiar de período o de filtro y tras cada acción.
  const [seleccion, setSeleccion] = useState<Set<number>>(new Set());
  const [procesandoLote, setProcesandoLote] = useState(false);

  // Datos de referencia: se cargan una vez.
  useEffect(() => {
    Promise.all([api.periodos(), api.instalaciones(), api.categorias()])
      .then(([ps, is, cs]) => {
        setPeriodos(ps);
        setInstalaciones(is);
        setCategorias(cs);
        setPeriodoId(ps[0]?.id ?? null);
        if (ps.length === 0) setCargando(false);
      })
      .catch((e) => {
        setError(mensajeError(e));
        setCargando(false);
      });
  }, []);

  // Registros y resumen del período: se recargan al cambiar de período o tras una acción.
  useEffect(() => {
    if (periodoId === null) return;
    let cancelado = false;
    Promise.all([api.registros(periodoId), api.resumen(periodoId)])
      .then(([rs, res]) => {
        if (cancelado) return;
        setRegistros(rs);
        setResumen(res);
        setError(null);
      })
      .catch((e) => {
        if (!cancelado) setError(mensajeError(e));
      })
      .finally(() => {
        if (!cancelado) setCargando(false);
      });
    return () => {
      cancelado = true;
    };
  }, [periodoId, version]);

  const periodo = periodos.find((p) => p.id === periodoId) ?? null;

  // Se muestra el período recién creado (la lista queda ordenada del más reciente al más antiguo).
  function periodoCreado(nuevo: Periodo) {
    setPeriodos((ps) => [...ps, nuevo].sort((a, b) => b.anio - a.anio));
    setPeriodoId(nuevo.id);
    setSeleccion(new Set());
    setUltimoCalculo(null);
    cerrarPanel();
    setAvisoEdicion(null);
    setError(null);
    setCargando(true);
  }
  function cerrarPanel() {
    setPanelAbierto(false);
    setEditando(null);
  }

  function abrirPanel(registro: Registro | null) {
    setAvisoEdicion(null);
    setEditando(registro);
    setPanelAbierto(true);
  }

  const sinFactor = useMemo(() => new Set(ultimoCalculo?.sinFactor ?? []), [ultimoCalculo]);
  const pendientes = registros.filter((r) => r.kgCo2e === null && !sinFactor.has(r.id)).length;
  const porEstado = useMemo(() => {
    const cuenta: Record<EstadoRegistro, number> = { borrador: 0, revisado: 0, aprobado: 0, bloqueado: 0 };
    for (const r of registros) cuenta[r.estado] = (cuenta[r.estado] ?? 0) + 1;
    return cuenta;
  }, [registros]);
  const registrosVisibles = useMemo(
    () => (filtroEstado === "todos" ? registros : registros.filter((r) => r.estado === filtroEstado)),
    [registros, filtroEstado],
  );

  // Solo cuentan los seleccionados que siguen visibles y seleccionables (tras recargar pueden haber cambiado).
  const seleccionados = useMemo(
    () => registrosVisibles.filter((r) => seleccion.has(r.id) && seleccionable(r)),
    [registrosVisibles, seleccion],
  );
  const seleccionablesFiltro = useMemo(() => registrosVisibles.filter(seleccionable), [registrosVisibles]);
  const porRevisarSel = seleccionados.filter((r) => r.estado === "borrador").map((r) => r.id);
  const porAprobarSel = seleccionados.filter((r) => r.estado === "revisado").map((r) => r.id);

  function seleccionar(ids: number[], marcar: boolean) {
    setSeleccion((actual) => {
      const nueva = new Set(actual);
      for (const id of ids) {
        if (marcar) nueva.add(id);
        else nueva.delete(id);
      }
      return nueva;
    });
  }

  async function transicionLote(ids: number[], estado: EstadoRegistro) {
    if (ids.length === 0) return;
    setProcesandoLote(true);
    setError(null);
    setAvisoEdicion(null);
    try {
      const r = await api.transicionRegistros(ids, estado);
      const n = r.cambiados.length;
      const hecho = estado === "revisado"
        ? (n === 1 ? "1 registro marcado como revisado." : `${n} registros marcados como revisados.`)
        : (n === 1 ? "1 registro aprobado." : `${n} registros aprobados.`);
      setAvisoEdicion(n > 0 ? hecho : null);
      if (r.rechazados.length > 0) {
        const m = r.rechazados.length;
        setError(`${m === 1 ? "1 registro no cambió" : `${m} registros no cambiaron`}: ${r.rechazados[0].mensaje}` +
          (m > 1 ? " (y otros). Recarga la tabla para ver su estado actual." : ""));
      }
      setSeleccion(new Set());
      setVersion((v) => v + 1);
    } catch (e) {
      setError(mensajeError(e));
    } finally {
      setProcesandoLote(false);
    }
  }

  // Marcar revisado o aprobar: un clic, sin diálogo (devolver pide motivo en DevolverRegistro).
  async function transicion(registro: Registro, estado: EstadoRegistro) {
    setCambiandoId(registro.id);
    setError(null);
    setAvisoEdicion(null);
    try {
      await api.transicionRegistro(registro.id, estado);
      const nombre = registro.referenciaDoc ?? `Registro ${registro.id}`;
      setAvisoEdicion(`${nombre}: ${ESTADOS_REGISTRO[estado].nombre.toLowerCase()}.`);
      setVersion((v) => v + 1);
    } catch (e) {
      setError(mensajeError(e));
    } finally {
      setCambiandoId(null);
    }
  }

  async function calcular() {
    if (periodoId === null) return;
    setCalculando(true);
    setError(null);
    setAvisoEdicion(null);
    try {
      setUltimoCalculo(await api.calcular(periodoId));
      setVersion((v) => v + 1);
    } catch (e) {
      setError(mensajeError(e));
    } finally {
      setCalculando(false);
    }
  }

  async function exportar(formato: FormatoExportacion) {
    if (periodoId === null) return;
    setExportando(formato);
    setError(null);
    try {
      const { archivo, nombre } = await api.exportar(periodoId, formato);
      guardarArchivo(archivo, nombre);
    } catch (e) {
      setError(mensajeError(e));
    } finally {
      setExportando(null);
    }
  }

  const conBotonFlotante = puedeEscribir && periodo !== null;
  const resumenUltimoCalculo = ultimoCalculo
    ? [
        ultimoCalculo.calculados === 1 ? "1 calculado" : `${ultimoCalculo.calculados} calculados`,
        ultimoCalculo.sinFactor.length > 0 ? `${ultimoCalculo.sinFactor.length} sin factor` : null,
        ultimoCalculo.errores.length > 0 ? `${ultimoCalculo.errores.length} con error` : null,
      ].filter(Boolean).join(" · ")
    : null;

  const tituloPanel = editando
    ? `Editar ${editando.referenciaDoc ?? `registro ${editando.id}`}`
    : "Nuevo registro";

  return (
    <Marco>
    <div className={conBotonFlotante ? "pagina pagina--con-flotante" : "pagina"}>
      <header className="encabezado">
        <div>
          <p className="encabezado__antetitulo">
            {usuario?.organizacion.nombre}
            {periodo && (
              <span className={periodo.bloqueado ? "estado estado--alerta" : "estado estado--ok"}>
                {periodo.bloqueado ? "Período cerrado" : "Período abierto"}
              </span>
            )}
          </p>
          <h1 className="cabecera__titulo">
            Inventario de emisiones{periodo ? ` ${periodo.anio}` : ""}
          </h1>
          <p className="cabecera__texto">
            Cada cifra se calcula desde un registro de actividad y el factor de emisión vigente.
          </p>
        </div>
        <div className="encabezado__acciones">
          {periodos.length > 1 && (
            <label className="campo campo--en-linea campo--periodo">
              <span>Período</span>
              <select
                value={periodoId ?? ""}
                onChange={(e) => {
                  setPeriodoId(Number(e.target.value));
                  setFiltroEstado("todos");
                  setSeleccion(new Set());
                  setUltimoCalculo(null);
                  cerrarPanel();
                  setAvisoEdicion(null);
                  setCargando(true);
                }}
              >
                {periodos.map((p) => (
                  <option key={p.id} value={p.id}>{p.anio}</option>
                ))}
              </select>
            </label>
          )}
          {esAdmin && periodo && (
            <CierrePeriodo
              key={periodo.id}
              periodo={periodo}
              onCambio={(bloqueado, aviso) => {
                setPeriodos((ps) => ps.map((p) => (p.id === periodo.id ? { ...p, bloqueado } : p)));
                cerrarPanel();
                setUltimoCalculo(null);
                setAvisoEdicion(aviso);
              }}
            />
          )}
          {esAdmin && periodos.length > 0 && (
            <NuevoPeriodo existentes={periodos.map((p) => p.anio)} onCreado={periodoCreado} />
          )}
        </div>
      </header>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}

      {avisoEdicion && <p className="mensaje mensaje--ok" role="status">{avisoEdicion}</p>}

      {ultimoCalculo && (
        <div className="mensaje mensaje--ok" role="status">
          <p>
            {ultimoCalculo.calculados === 1
              ? "1 registro calculado."
              : `${ultimoCalculo.calculados} registros calculados.`}
          </p>
          {ultimoCalculo.sinFactor.length > 0 && (
            <p>
              {ultimoCalculo.sinFactor.length === 1
                ? "1 registro no tiene factor aplicable."
                : `${ultimoCalculo.sinFactor.length} registros no tienen factor aplicable.`}{" "}
              Revisa que la categoría, la unidad y la fecha coincidan con un factor vigente.
            </p>
          )}
          {ultimoCalculo.errores.map((e) => (
            <p key={e.registroId}>Registro {e.registroId}: {e.mensaje}</p>
          ))}
        </div>
      )}

      {cargando && !error ? (
        <p className="vacio">Cargando inventario…</p>
      ) : periodo === null ? (
        !error && (esAdmin ? (
          <section className="tarjeta vacio-accion" aria-labelledby="titulo-sin-periodos">
            <h2 id="titulo-sin-periodos" className="seccion__titulo">Crea el primer período</h2>
            <p className="vacio">Cada inventario corresponde a un año. Crea el período para empezar a registrar actividad.</p>
            <NuevoPeriodo existentes={[]} onCreado={periodoCreado} abiertoAlInicio />
          </section>
        ) : (
          <p className="vacio">Todavía no hay períodos de reporte. Pide a un administrador de tu organización que cree uno.</p>
        ))
      ) : (
        <>
          <div className="tarjeta resumen">
            <Banda resumen={resumen} />
            <dl className="cifras">
              <div>
                <dt>Registros</dt>
                <dd>{registros.length}</dd>
              </div>
              <div>
                <dt>Sin calcular</dt>
                <dd className={pendientes > 0 ? "cifras--alerta" : undefined}>
                  {pendientes}
                  <span className="cifras__nota">
                    {pendientes > 0 ? "Todavía no suman al total" : "Todo incluido en el total"}
                  </span>
                </dd>
              </div>
              <div>
                <dt>Por revisar</dt>
                <dd className={puedeRevisar && porEstado.borrador > 0 ? "cifras--alerta" : undefined}>
                  {porEstado.borrador}
                  <span className="cifras__nota">
                    {porEstado.revisado > 0
                      ? `${porEstado.revisado} ${porEstado.revisado === 1 ? "espera" : "esperan"} aprobación`
                      : porEstado.borrador === 0 && registros.length > 0 ? "Todo aprobado" : "Ninguno por aprobar"}
                  </span>
                </dd>
              </div>
              <div>
                <dt>Sin factor aplicable</dt>
                <dd className={sinFactor.size > 0 ? "cifras--alerta" : undefined}>
                  {ultimoCalculo ? sinFactor.size : "—"}
                  <span className="cifras__nota">
                    {ultimoCalculo ? "En el último cálculo" : "Se sabe al calcular"}
                  </span>
                </dd>
              </div>
            </dl>
          </div>

          <section className="seccion" aria-labelledby="titulo-registros">
            <div className="seccion__barra">
              <h2 id="titulo-registros" className="seccion__titulo">
                Registros de actividad
                <span className="seccion__contador">{registros.length}</span>
              </h2>
              <div className="herramientas">
                <div className="segmentado" role="group" aria-label="Descargar inventario del período">
                  <button className="boton boton--secundario" type="button" onClick={() => exportar("xlsx")}
                    disabled={exportando !== null}>
                    <Icono nombre="descarga" />
                    {exportando === "xlsx" ? "Generando…" : "Excel"}
                  </button>
                  <button className="boton boton--secundario" type="button" onClick={() => exportar("pdf")}
                    disabled={exportando !== null}>
                    {exportando === "pdf" ? "Generando…" : "PDF"}
                  </button>
                </div>
                {puedeEscribir && (
                  <button className="boton boton--secundario" type="button"
                    onClick={() => { setAvisoEdicion(null); cerrarPanel(); setImportarAbierto(true); }}
                    disabled={periodo.bloqueado}
                    title={periodo.bloqueado ? "El período está cerrado" : undefined}>
                    Importar Excel o CSV
                  </button>
                )}
                {puedeEscribir && (
                  <button className="boton" type="button" onClick={() => abrirPanel(null)}
                    disabled={periodo.bloqueado}
                    title={periodo.bloqueado ? "El período está cerrado" : undefined}>
                    <Icono nombre="mas" />
                    Nuevo registro
                  </button>
                )}
              </div>
            </div>
            {registros.length > 0 && (
              <div className="segmentado filtro-estado" role="group" aria-label="Filtrar registros por estado">
                {(["todos", "borrador", "revisado", "aprobado"] as const).map((e) => (
                  <button key={e} type="button" aria-pressed={filtroEstado === e}
                    className={`boton boton--chico ${filtroEstado === e ? "" : "boton--secundario"}`}
                    onClick={() => { setFiltroEstado(e); setSeleccion(new Set()); }}>
                    {e === "todos" ? "Todos" : ESTADOS_REGISTRO[e].nombre}
                    <span className="filtro-estado__cuenta">{e === "todos" ? registros.length : porEstado[e]}</span>
                  </button>
                ))}
              </div>
            )}
            {puedeRevisar && !periodo.bloqueado && seleccionados.length > 0 && (
              <div className="seleccion" role="region" aria-label="Acciones para los registros seleccionados">
                <p className="seleccion__cuenta" aria-live="polite">
                  <strong>{seleccionados.length}</strong> {seleccionados.length === 1 ? "seleccionado" : "seleccionados"}
                  {seleccionados.length < seleccionablesFiltro.length && (
                    <button type="button" className="boton-enlace"
                      onClick={() => seleccionar(seleccionablesFiltro.map((r) => r.id), true)}>
                      Seleccionar los {seleccionablesFiltro.length} de {filtroEstado === "todos" ? "este período" : "este filtro"}
                    </button>
                  )}
                </p>
                <div className="seleccion__acciones">
                  {porRevisarSel.length > 0 && (
                    <button type="button" className="boton boton--chico boton--secundario" disabled={procesandoLote}
                      onClick={() => transicionLote(porRevisarSel, "revisado")}>
                      Marcar revisados ({porRevisarSel.length})
                    </button>
                  )}
                  {porAprobarSel.length > 0 && (
                    <button type="button" className="boton boton--chico" disabled={procesandoLote}
                      onClick={() => transicionLote(porAprobarSel, "aprobado")}>
                      Aprobar ({porAprobarSel.length})
                    </button>
                  )}
                  <button type="button" className="boton boton--chico boton--secundario" disabled={procesandoLote}
                    onClick={() => setSeleccion(new Set())}>
                    Quitar selección
                  </button>
                </div>
                {porRevisarSel.length > 0 && porAprobarSel.length > 0 && (
                  <p className="seleccion__nota">
                    Los borradores primero se marcan como revisados; después se pueden aprobar.
                  </p>
                )}
              </div>
            )}
            {registros.length > 0 && registrosVisibles.length === 0 ? (
              <p className="vacio">No hay registros en estado «{ESTADOS_REGISTRO[filtroEstado as EstadoRegistro].nombre.toLowerCase()}».</p>
            ) : (
            <TablaRegistros
                key={`${periodo.id}-${filtroEstado}`}
                registros={registrosVisibles}
                sinFactor={sinFactor}
                editandoId={panelAbierto ? editando?.id ?? null : null}
                periodoBloqueado={periodo.bloqueado}
                puedeEditar={puedeEscribir}
                onEditar={(r) => abrirPanel(r)}
                onEliminar={(r) => { setAvisoEdicion(null); setPorEliminar(r); }}
                puedeRevisar={puedeRevisar}
                cambiandoId={cambiandoId}
                procesandoLote={procesandoLote}
                onTransicion={transicion}
                onDevolver={(r) => { setAvisoEdicion(null); setPorDevolver(r); }}
                onVerOrigen={setVerOrigen}
                onVerEvidencias={setVerEvidencias}
                seleccion={seleccion}
                onSeleccionar={seleccionar}
              />
            )}

            <TrazabilidadRegistro registro={verOrigen} onCerrar={() => setVerOrigen(null)} />

            <EvidenciasRegistro registro={verEvidencias} puedeAdjuntar={puedeEscribir && !periodo.bloqueado}
              onCerrar={() => setVerEvidencias(null)} onCambio={() => setVersion((v) => v + 1)} />

            {puedeRevisar && (
              <DevolverRegistro
                registro={porDevolver}
                onCerrar={() => setPorDevolver(null)}
                onDevuelto={(r) => {
                  setPorDevolver(null);
                  setAvisoEdicion(`${r.referenciaDoc ?? `Registro ${r.id}`} rechazado: volvió a borrador. El motivo quedó en el historial.`);
                  setVersion((v) => v + 1);
                }}
              />
            )}

            {puedeEscribir && (
              <ImportarRegistros
                key={periodo.id}
                abierto={importarAbierto}
                periodo={periodo}
                instalaciones={instalaciones}
                categorias={categorias}
                onCerrar={() => setImportarAbierto(false)}
                onImportado={(creados) => {
                  setImportarAbierto(false);
                  setUltimoCalculo(null);
                  setAvisoEdicion(creados === 1
                    ? "Se importó 1 registro en borrador. Calcula el período para incluirlo en el total."
                    : `Se importaron ${creados} registros en borrador. Calcula el período para incluirlos en el total.`);
                  setVersion((v) => v + 1);
                }}
              />
            )}

            <EliminarRegistro
              registro={porEliminar}
              onCerrar={() => setPorEliminar(null)}
              onEliminado={(r, kg) => {
                setPorEliminar(null);
                if (editando?.id === r.id) cerrarPanel();
                setUltimoCalculo((u) => (u ? { ...u, sinFactor: u.sinFactor.filter((x) => x !== r.id) } : u));
                setAvisoEdicion(kg !== null
                  ? `Registro eliminado. El total del período bajó ${formatoKg(kg)} kg CO₂e.`
                  : "Registro eliminado. No estaba incluido en el total.");
                // Recarga los registros y el resumen: el total ya no incluye el registro eliminado.
                setVersion((v) => v + 1);
              }}
            />
          </section>

          {puedeEscribir && (
            <Dialogo abierto={panelAbierto} onCerrar={cerrarPanel} titulo={tituloPanel} variante="lateral"
              descripcion={editando
                ? editando.estado === "revisado"
                  ? "Al guardar, el registro vuelve a quedar sin calcular y en borrador, para una nueva revisión."
                  : "Al guardar, el registro vuelve a quedar sin calcular."
                : `Actividad del período ${periodo.anio}. Puedes agregar varios seguidos.`}>
              <FormRegistro
                key={editando ? `editar-${editando.id}` : `nuevo-${periodo.id}`}
                periodo={periodo}
                instalaciones={instalaciones}
                categorias={categorias}
                onCreado={() => setVersion((v) => v + 1)}
                registro={editando ?? undefined}
                onCancelar={cerrarPanel}
                onEditado={(id) => {
                  cerrarPanel();
                  // El cálculo anterior queda anulado: si estaba sin factor, vuelve a pendiente.
                  setUltimoCalculo((u) => (u ? { ...u, sinFactor: u.sinFactor.filter((x) => x !== id) } : u));
                  setAvisoEdicion("Registro actualizado. Calcula el período para incluirlo de nuevo en el total.");
                  setVersion((v) => v + 1);
                }}
              />
            </Dialogo>
          )}
        </>
      )}

      {/* Siempre visible al recorrer la tabla: el resumen del último cálculo va junto al botón
          porque el detalle aparece arriba de la página, fuera de la vista. */}
      {conBotonFlotante && (
        <div className="calcular-flotante">
          {resumenUltimoCalculo && !calculando && (
            <p className="calcular-flotante__estado" role="status">{resumenUltimoCalculo}</p>
          )}
          <button className="boton calcular-flotante__boton" type="button" onClick={calcular}
            disabled={calculando || periodo.bloqueado}
            title={periodo.bloqueado ? "El período está cerrado" : undefined}>
            <Icono nombre="calcular" />
            {calculando ? "Calculando…" : "Calcular período"}
            {!calculando && pendientes > 0 && (
              <span className="calcular-flotante__pendientes">
                {pendientes}<span className="solo-lectores"> {pendientes === 1 ? "registro sin calcular" : "registros sin calcular"}</span>
              </span>
            )}
          </button>
        </div>
      )}
    </div>
    </Marco>
  );
}
