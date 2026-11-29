import { useEffect, useRef, useState, type FormEvent } from "react";
import { api, ErrorApi } from "../api";
import { ALCANCES } from "../formato";
import type { Categoria, CodigoAlcance, Instalacion, Periodo, Registro } from "../tipos";

type Props = {
  periodo: Periodo;
  instalaciones: Instalacion[];
  categorias: Categoria[];
  onCreado: () => void;
  // Modo edición: si llega un registro, el formulario lo carga y guarda con PUT.
  registro?: Registro;
  onEditado?: (id: number) => void;
  onCancelar?: () => void;
};

const UNIDADES = ["l", "gal", "kWh", "MWh", "km", "kg", "t", "usd"];

export function FormRegistro({
  periodo, instalaciones, categorias, onCreado, registro, onEditado, onCancelar,
}: Props) {
  const [instalacionId, setInstalacionId] = useState(String(registro?.instalacionId ?? instalaciones[0]?.id ?? ""));
  const [categoriaId, setCategoriaId] = useState(String(registro?.categoriaId ?? categorias[0]?.id ?? ""));
  const [cantidad, setCantidad] = useState(registro ? String(registro.cantidad) : "");
  const [unidad, setUnidad] = useState(registro?.unidad ?? "");
  const [fechaInicio, setFechaInicio] = useState(registro?.fechaInicio ?? `${periodo.anio}-01-01`);
  const [fechaFin, setFechaFin] = useState(registro?.fechaFin ?? `${periodo.anio}-01-31`);
  const [documento, setDocumento] = useState(registro?.referenciaDoc ?? "");
  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [exito, setExito] = useState(false);
  const formRef = useRef<HTMLFormElement>(null);

  // Al abrir la edición, lleva el foco al primer campo para que se note el cambio de modo.
  useEffect(() => {
    if (!registro) return;
    formRef.current?.scrollIntoView({ block: "nearest" });
    formRef.current?.querySelector<HTMLElement>("select, input")?.focus();
  }, [registro]);

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setExito(false);

    const valor = Number(cantidad.replace(",", "."));
    if (!Number.isFinite(valor) || valor <= 0) {
      setError("La cantidad debe ser un número mayor que cero.");
      return;
    }
    if (fechaFin < fechaInicio) {
      setError("La fecha de término no puede ser anterior a la de inicio.");
      return;
    }

    setEnviando(true);
    try {
      const datos = {
        instalacionId: Number(instalacionId),
        categoriaId: Number(categoriaId),
        fechaInicio,
        fechaFin,
        cantidad: valor,
        unidad: unidad.trim(),
        referenciaDoc: documento.trim() || null,
      };
      if (registro) {
        await api.editarRegistro(registro.id, datos);
        onEditado?.(registro.id);
      } else {
        await api.crearRegistro({ ...datos, periodoId: periodo.id });
        setCantidad("");
        setDocumento("");
        setExito(true);
        onCreado();
      }
    } catch (err) {
      setError(
        err instanceof ErrorApi && err.estado === 0
          ? "No se pudo conectar con la API."
          : err instanceof Error
            ? err.message
            : "No se pudo guardar el registro.",
      );
    } finally {
      setEnviando(false);
    }
  }

  const alcances: CodigoAlcance[] = ["1", "2", "3"];

  return (
    <form className="formulario" onSubmit={enviar} ref={formRef}>
      <label className="campo">
        <span>Instalación</span>
        <select value={instalacionId} onChange={(e) => setInstalacionId(e.target.value)} required>
          {instalaciones.map((i) => (
            <option key={i.id} value={i.id}>{i.nombre}</option>
          ))}
        </select>
      </label>

      <label className="campo">
        <span>Categoría</span>
        <select value={categoriaId} onChange={(e) => setCategoriaId(e.target.value)} required>
          {alcances.map((a) => {
            const delAlcance = categorias.filter((c) => c.alcance === a);
            return delAlcance.length === 0 ? null : (
              <optgroup key={a} label={ALCANCES[a].nombre}>
                {delAlcance.map((c) => (
                  <option key={c.id} value={c.id}>{c.nombre}</option>
                ))}
              </optgroup>
            );
          })}
        </select>
      </label>

      <div className="campo-par">
        <label className="campo">
          <span>Cantidad</span>
          <input
            inputMode="decimal"
            value={cantidad}
            onChange={(e) => setCantidad(e.target.value)}
            placeholder="1000"
            required
          />
        </label>
        <label className="campo">
          <span>Unidad</span>
          <input
            list="unidades"
            value={unidad}
            onChange={(e) => setUnidad(e.target.value)}
            placeholder="l"
            required
          />
          <datalist id="unidades">
            {UNIDADES.map((u) => (
              <option key={u} value={u} />
            ))}
          </datalist>
        </label>
      </div>

      <div className="campo-par">
        <label className="campo">
          <span>Desde</span>
          <input type="date" value={fechaInicio} onChange={(e) => setFechaInicio(e.target.value)} required />
        </label>
        <label className="campo">
          <span>Hasta</span>
          <input type="date" value={fechaFin} onChange={(e) => setFechaFin(e.target.value)} required />
        </label>
      </div>

      <label className="campo">
        <span>Número de factura o documento</span>
        <input value={documento} onChange={(e) => setDocumento(e.target.value)} placeholder="FAC-005" />
      </label>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {exito && (
        <p className="mensaje mensaje--ok" role="status">
          Registro agregado. Calcula el período para incluirlo en el total.
        </p>
      )}

      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando}>
          {enviando ? "Guardando…" : registro ? "Guardar cambios" : "Agregar registro"}
        </button>
        {registro && (
          <button
            className="boton boton--secundario"
            type="button"
            onClick={onCancelar}
            disabled={enviando}
          >
            Cancelar
          </button>
        )}
      </div>
    </form>
  );
}
