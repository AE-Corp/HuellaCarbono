import { useEffect, useRef } from "react";
import type { EstadoRegistro, Registro } from "../tipos";
import { ALCANCES, ESTADOS_REGISTRO, formatoCantidad, formatoFecha, formatoKg } from "../formato";
import { Icono } from "./Icono";
import { Paginacion } from "./Paginacion";
import { usePaginacion } from "./usePaginacion";

type Props = {
  registros: Registro[];
  sinFactor: Set<number>;
  editandoId: number | null;
  periodoBloqueado: boolean;
  // false para roles de solo lectura: no se muestra la columna de acciones
  puedeEditar: boolean;
  onEditar: (registro: Registro) => void;
  onEliminar: (registro: Registro) => void;
  // Solo el revisor: marca revisado, aprueba o devuelve a borrador.
  puedeRevisar: boolean;
  // Registro con un cambio de estado en curso (sus botones quedan deshabilitados).
  cambiandoId: number | null;
  onTransicion: (registro: Registro, estado: EstadoRegistro) => void;
  onDevolver: (registro: Registro) => void;
  // «¿De dónde sale?»: abre el factor y la fuente del cálculo (todos los roles).
  onVerOrigen: (registro: Registro) => void;
  // Respaldo adjunto del registro (todos los roles lo ven).
  onVerEvidencias: (registro: Registro) => void;
  // Selección múltiple del revisor (registros en borrador o revisados de un período abierto).
  seleccion: Set<number>;
  // Mientras se aplica una acción a la selección, se deshabilitan las casillas y los botones de revisión.
  procesandoLote: boolean;
  onSeleccionar: (ids: number[], marcar: boolean) => void;
};

// Solo se seleccionan los registros que el revisor puede hacer avanzar: borrador → revisado → aprobado.
export const seleccionable = (r: Registro) => r.estado === "borrador" || r.estado === "revisado";

function CasillaTodos({ marcados, total, deshabilitada, onCambio }: {
  marcados: number; total: number; deshabilitada: boolean; onCambio: (marcar: boolean) => void;
}) {
  const ref = useRef<HTMLInputElement>(null);
  useEffect(() => {
    if (ref.current) ref.current.indeterminate = marcados > 0 && marcados < total;
  }, [marcados, total]);
  return (
    <input ref={ref} type="checkbox" className="casilla" checked={total > 0 && marcados === total} disabled={deshabilitada || total === 0}
      onChange={(e) => onCambio(e.target.checked)} aria-label="Seleccionar los registros de esta página" />
  );
}

const ESTADOS_EDITABLES = ["borrador", "revisado"];
const NO_EDITABLE = "Solo se pueden editar o eliminar registros en borrador o revisados, en períodos abiertos. " +
  "Un registro aprobado se edita cuando el revisor lo rechaza y vuelve a borrador.";

export function TablaRegistros({
  registros, sinFactor, editandoId, periodoBloqueado, puedeEditar, onEditar, onEliminar,
  puedeRevisar, cambiandoId, onTransicion, onDevolver, onVerOrigen, onVerEvidencias, seleccion, procesandoLote, onSeleccionar,
}: Props) {
  const conAcciones = puedeEditar || puedeRevisar;
  const conSeleccion = puedeRevisar && !periodoBloqueado;
  const { visibles, arriba, props } = usePaginacion(registros);
  const seleccionablesPagina = visibles.filter(seleccionable).map((r) => r.id);
  const marcadosPagina = seleccionablesPagina.filter((id) => seleccion.has(id)).length;

  if (registros.length === 0) {
    return (
      <p className="vacio">
        {puedeEditar
          ? "Este período no tiene registros. Agrega el primero con «Nuevo registro»."
          : "Este período no tiene registros."}
      </p>
    );
  }

  return (
    <>
    <div ref={arriba} className="tabla__envoltorio tabla__envoltorio--paginada">
      <table className="tabla">
        <caption className="solo-lectores">Registros de actividad del período</caption>
        <thead>
          <tr>
            {conSeleccion && (
              <th scope="col" className="tabla__casilla">
                <CasillaTodos marcados={marcadosPagina} total={seleccionablesPagina.length} deshabilitada={procesandoLote}
                  onCambio={(marcar) => onSeleccionar(seleccionablesPagina, marcar)} />
              </th>
            )}
            <th scope="col">Documento</th>
            <th scope="col">Categoría</th>
            <th scope="col">Fecha</th>
            <th scope="col" className="tabla__num">Cantidad</th>
            <th scope="col" className="tabla__num">Emisión (kg CO₂e)</th>
            <th scope="col">Estado</th>
            {conAcciones && <th scope="col"><span className="solo-lectores">Acciones</span></th>}
          </tr>
        </thead>
        <tbody>
          {visibles.map((r) => {
            const editable = !periodoBloqueado && ESTADOS_EDITABLES.includes(r.estado);
            const nombre = r.referenciaDoc ?? `registro ${r.id}`;
            const estado = ESTADOS_REGISTRO[r.estado] ?? { nombre: r.estado, tono: "" };
            const ocupado = periodoBloqueado || procesandoLote || cambiandoId === r.id;
            return (
              <tr key={r.id} className={r.id === editandoId ? "tabla__fila--editando"
                : seleccion.has(r.id) ? "tabla__fila--seleccionada" : undefined}>
                {conSeleccion && (
                  <td className="tabla__casilla">
                    {seleccionable(r) && (
                      <input type="checkbox" className="casilla" checked={seleccion.has(r.id)} disabled={procesandoLote}
                        onChange={(e) => onSeleccionar([r.id], e.target.checked)}
                        aria-label={`Seleccionar ${nombre}`} />
                    )}
                  </td>
                )}
                <td>
                  <span className="documento">
                    {r.referenciaDoc ?? "Sin documento"}
                    <button type="button" className={`evidencias-boton ${r.evidencias > 0 ? "evidencias-boton--con" : ""}`}
                      onClick={() => onVerEvidencias(r)}
                      title={r.evidencias > 0 ? "Ver el respaldo adjunto" : "Sin respaldo adjunto"}
                      aria-label={r.evidencias === 0 ? `Evidencias de ${nombre}: ninguna`
                        : `Evidencias de ${nombre}: ${r.evidencias}`}>
                      <Icono nombre="clip" />
                      {r.evidencias > 0 && <span>{r.evidencias}</span>}
                    </button>
                  </span>
                </td>
                <td>
                  <span className="categoria">
                    <span className="categoria__marca" style={{ background: ALCANCES[r.alcance].color }} />
                    <span>
                      {r.categoria}
                      <small className="categoria__alcance">{ALCANCES[r.alcance].nombre}</small>
                    </span>
                  </span>
                </td>
                <td>{formatoFecha(r.fechaInicio)}</td>
                <td className="tabla__num">
                  {formatoCantidad(r.cantidad)} {r.unidad}
                </td>
                <td className="tabla__num">
                  {r.kgCo2e !== null ? (
                    <button type="button" className="origen" onClick={() => onVerOrigen(r)}
                      title="¿De dónde sale?" aria-label={`${formatoKg(r.kgCo2e)} kg CO₂e: ver de dónde sale (${nombre})`}>
                      {formatoKg(r.kgCo2e)}
                    </button>
                  ) : sinFactor.has(r.id) ? (
                    <span className="estado estado--alerta">Sin factor aplicable</span>
                  ) : (
                    <span className="estado">Sin calcular</span>
                  )}
                </td>
                <td><span className={`estado ${estado.tono}`}>{estado.nombre}</span></td>
                {puedeRevisar && (
                  <td className="tabla__acciones">
                    {r.estado === "borrador" && (
                      <button type="button" className="boton boton--chico boton--secundario"
                        onClick={() => onTransicion(r, "revisado")} disabled={ocupado}
                        aria-label={`Marcar revisado ${nombre}`}>
                        Marcar revisado
                      </button>
                    )}
                    {r.estado === "revisado" && (
                      <button type="button" className="boton boton--chico"
                        onClick={() => onTransicion(r, "aprobado")} disabled={ocupado}
                        aria-label={`Aprobar ${nombre}`}>
                        Aprobar
                      </button>
                    )}
                    {(r.estado === "revisado" || r.estado === "aprobado") && (
                      <button type="button" className="boton boton--chico boton--secundario boton--peligro-suave"
                        onClick={() => onDevolver(r)} disabled={ocupado}
                        aria-label={`Rechazar ${nombre}`} title="Rechazar: vuelve a borrador con un motivo">
                        Rechazar
                      </button>
                    )}
                  </td>
                )}
                {puedeEditar && (
                  <td className="tabla__acciones">
                    <button
                      type="button"
                      className="boton boton--chico boton--secundario"
                      onClick={() => onEditar(r)}
                      disabled={!editable}
                      title={editable ? undefined : NO_EDITABLE}
                      aria-label={`Editar ${nombre}`}
                    >
                      Editar
                    </button>
                    <button
                      type="button"
                      className="boton boton--chico boton--secundario boton--peligro-suave"
                      onClick={() => onEliminar(r)}
                      disabled={!editable}
                      title={editable ? undefined : NO_EDITABLE}
                      aria-label={`Eliminar ${nombre}`}
                    >
                      Eliminar
                    </button>
                  </td>
                )}
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
    <Paginacion etiqueta="Páginas de registros" {...props} />
    </>
  );
}
