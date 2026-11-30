import { useEffect, useMemo, useState } from "react";
import { api, ErrorApi, type FormatoExportacion } from "./api";
import { Banda } from "./componentes/Banda";
import { FormRegistro } from "./componentes/FormRegistro";
import { NuevoPeriodo } from "./componentes/NuevoPeriodo";
import { BarraCuenta } from "./componentes/BarraCuenta";
import { TablaRegistros } from "./componentes/TablaRegistros";
import { useSesion } from "./sesion";
import type {
  Categoria, Instalacion, Periodo, Registro, ResultadoCalculo, Resumen,
} from "./tipos";

function mensajeError(e: unknown): string {
  if (e instanceof ErrorApi && e.estado === 0) {
    return "No se pudo conectar con la API. Inicia la API con «dotnet run --project src/HuellaCarbono.Api» y recarga la página.";
  }
  return e instanceof Error ? e.message : "Ocurrió un error inesperado.";
}

export default function Inventario() {
  const { usuario } = useSesion();
  // Administradores y analistas escriben; revisores y auditores solo consultan.
  const puedeEscribir = usuario?.rol === "admin" || usuario?.rol === "analista";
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
  const [avisoEdicion, setAvisoEdicion] = useState<string | null>(null);
  const [exportando, setExportando] = useState<FormatoExportacion | null>(null);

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
    setEditando(null);
    setAvisoEdicion(null);
    setError(null);
    setCargando(true);
  }
  const sinFactor = useMemo(() => new Set(ultimoCalculo?.sinFactor ?? []), [ultimoCalculo]);
  const pendientes = registros.filter((r) => r.kgCo2e === null && !sinFactor.has(r.id)).length;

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

  return (
    <div className={conBotonFlotante ? "pagina pagina--con-flotante" : "pagina"}>
      <BarraCuenta />
      <header className="cabecera">
        <div>
          <h1 className="cabecera__titulo">
            Inventario de emisiones{periodo ? ` ${periodo.anio}` : ""}
          </h1>
          <p className="cabecera__texto">
            Cada cifra se calcula desde un registro de actividad y el factor de emisión vigente.
          </p>
        </div>
        <div className="acciones">
          {periodos.length > 1 && (
            <label className="campo campo--en-linea">
              <span>Período</span>
              <select
                value={periodoId ?? ""}
                onChange={(e) => {
                  setPeriodoId(Number(e.target.value));
                  setUltimoCalculo(null);
                  setEditando(null);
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
          {esAdmin && periodos.length > 0 && (
            <NuevoPeriodo existentes={periodos.map((p) => p.anio)} onCreado={periodoCreado} />
          )}
          {periodoId !== null && (
            <div className="exportar" role="group" aria-label="Exportar inventario del período">
              <button className="boton boton--secundario" type="button" onClick={() => exportar("xlsx")}
                disabled={exportando !== null}>
                {exportando === "xlsx" ? "Generando…" : "Descargar Excel"}
              </button>
              <button className="boton boton--secundario" type="button" onClick={() => exportar("pdf")}
                disabled={exportando !== null}>
                {exportando === "pdf" ? "Generando…" : "Descargar PDF"}
              </button>
            </div>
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
          <section className="periodo-vacio" aria-labelledby="titulo-sin-periodos">
            <h2 id="titulo-sin-periodos" className="seccion__titulo">Crea el primer período</h2>
            <p className="vacio">Cada inventario corresponde a un año. Crea el período para empezar a registrar actividad.</p>
            <NuevoPeriodo existentes={[]} onCreado={periodoCreado} abiertoAlInicio />
          </section>
        ) : (
          <p className="vacio">Todavía no hay períodos de reporte. Pide a un administrador de tu organización que cree uno.</p>
        ))
      ) : (
        <main className="cuerpo">
          <Banda resumen={resumen} />

          {pendientes > 0 && (
            <p className="mensaje mensaje--aviso" role="status">
              {pendientes === 1 ? "1 registro sin calcular" : `${pendientes} registros sin calcular`}:
              el total no los incluye todavía.
            </p>
          )}

          <div className={puedeEscribir ? "columnas" : "columnas columnas--una"}>
            <section aria-labelledby="titulo-registros">
              <h2 id="titulo-registros" className="seccion__titulo">Registros de actividad</h2>
              <TablaRegistros
                registros={registros}
                sinFactor={sinFactor}
                editandoId={editando?.id ?? null}
                periodoBloqueado={periodo.bloqueado}
                puedeEditar={puedeEscribir}
                onEditar={(r) => {
                  setAvisoEdicion(null);
                  setEditando(r);
                }}
              />
            </section>

            {puedeEscribir && (
            <aside aria-labelledby="titulo-nuevo">
              <h2 id="titulo-nuevo" className="seccion__titulo">
                {editando ? `Editar ${editando.referenciaDoc ?? `registro ${editando.id}`}` : "Nuevo registro"}
              </h2>
              <FormRegistro
                key={editando ? `editar-${editando.id}` : `nuevo-${periodo.id}`}
                periodo={periodo}
                instalaciones={instalaciones}
                categorias={categorias}
                onCreado={() => setVersion((v) => v + 1)}
                registro={editando ?? undefined}
                onCancelar={() => setEditando(null)}
                onEditado={(id) => {
                  setEditando(null);
                  // El cálculo anterior queda anulado: si estaba sin factor, vuelve a pendiente.
                  setUltimoCalculo((u) => (u ? { ...u, sinFactor: u.sinFactor.filter((x) => x !== id) } : u));
                  setAvisoEdicion("Registro actualizado. Calcula el período para incluirlo de nuevo en el total.");
                  setVersion((v) => v + 1);
                }}
              />
            </aside>
            )}
          </div>
        </main>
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
            title={periodo.bloqueado ? "El período está bloqueado" : undefined}>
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
  );
}
