import { useEffect, useMemo, useState } from "react";
import { ESTADOS_REGISTRO, formatoKg } from "./formato";
import { api, ErrorApi, type FormatoExportacion } from "./api";
import { Banda } from "./componentes/Banda";
import { FormRegistro } from "./componentes/FormRegistro";
import { NuevoPeriodo } from "./componentes/NuevoPeriodo";
import { CierrePeriodo } from "./componentes/CierrePeriodo";
import { Dialogo } from "./componentes/Dialogo";
import { DevolverRegistro } from "./componentes/DevolverRegistro";
import { EliminarRegistro } from "./componentes/EliminarRegistro";
import { Icono } from "./componentes/Icono";
import { Marco } from "./componentes/Marco";
import { ImportarRegistros } from "./componentes/ImportarRegistros";
import { TablaRegistros } from "./componentes/TablaRegistros";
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
      const url = URL.createObjectURL(archivo);
      const enlace = document.createElement("a");
      enlace.href = url;
      enlace.download = nombre;
      enlace.click();
      setTimeout(() => URL.revokeObjectURL(url), 0);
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
                    onClick={() => setFiltroEstado(e)}>
                    {e === "todos" ? "Todos" : ESTADOS_REGISTRO[e].nombre}
                    <span className="filtro-estado__cuenta">{e === "todos" ? registros.length : porEstado[e]}</span>
                  </button>
                ))}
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
                onTransicion={transicion}
                onDevolver={(r) => { setAvisoEdicion(null); setPorDevolver(r); }}
                onVerOrigen={setVerOrigen}
              />
            )}

            <TrazabilidadRegistro registro={verOrigen} onCerrar={() => setVerOrigen(null)} />

            {puedeRevisar && (
              <DevolverRegistro
                registro={porDevolver}
                onCerrar={() => setPorDevolver(null)}
                onDevuelto={(r) => {
                  setPorDevolver(null);
                  setAvisoEdicion(`${r.referenciaDoc ?? `Registro ${r.id}`} devuelto a borrador. El motivo quedó en el historial.`);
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
