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

// Cómo se guarda y se muestra cada unidad que puede llegar de la API (que las envía en minúsculas).
const UNIDADES: Record<string, { valor: string; etiqueta: string }> = {
  l: { valor: "l", etiqueta: "l (litros)" },
  gal: { valor: "gal", etiqueta: "gal (galones)" },
  m3: { valor: "m3", etiqueta: "m³" },
  kwh: { valor: "kWh", etiqueta: "kWh" },
  mwh: { valor: "MWh", etiqueta: "MWh" },
  gj: { valor: "GJ", etiqueta: "GJ" },
  km: { valor: "km", etiqueta: "km" },
  mi: { valor: "mi", etiqueta: "mi (millas)" },
  kg: { valor: "kg", etiqueta: "kg" },
  t: { valor: "t", etiqueta: "t (toneladas)" },
  lb: { valor: "lb", etiqueta: "lb (libras)" },
  usd: { valor: "usd", etiqueta: "USD" },
};

const opcionDe = (codigo: string) => UNIDADES[codigo] ?? { valor: codigo, etiqueta: codigo };

// Unidades aplicables a una categoría, según sus factores de emisión.
const unidadesDe = (categorias: Categoria[], categoriaId: string) =>
  (categorias.find((c) => String(c.id) === categoriaId)?.unidades ?? []).map(opcionDe);

export function FormRegistro({
  periodo, instalaciones, categorias, onCreado, registro, onEditado, onCancelar,
}: Props) {
  const [instalacionId, setInstalacionId] = useState(String(registro?.instalacionId ?? instalaciones[0]?.id ?? ""));
  const [categoriaId, setCategoriaId] = useState(String(registro?.categoriaId ?? categorias[0]?.id ?? ""));
  const [cantidad, setCantidad] = useState(registro ? String(registro.cantidad) : "");
  const [unidad, setUnidad] = useState(
    registro?.unidad ?? unidadesDe(categorias, String(categorias[0]?.id ?? ""))[0]?.valor ?? "",
  );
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

  const opciones = unidadesDe(categorias, categoriaId);
  // Al editar un registro antiguo cuya unidad ya no aplica, se muestra igual para no cambiarla sin aviso.
  const unidadHeredada =
    registro && String(registro.categoriaId) === categoriaId && unidad === registro.unidad &&
    !opciones.some((o) => o.valor.toLowerCase() === unidad.toLowerCase())
      ? unidad
      : null;
  const sinUnidades = opciones.length === 0 && unidadHeredada === null;

  function cambiarCategoria(id: string) {
    setCategoriaId(id);
    const nuevas = unidadesDe(categorias, id);
    if (!nuevas.some((o) => o.valor.toLowerCase() === unidad.toLowerCase())) setUnidad(nuevas[0]?.valor ?? "");
  }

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
        <select value={categoriaId} onChange={(e) => cambiarCategoria(e.target.value)} required>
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

      <div className="campo-par campo-par--cantidad">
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
        <label className="campo campo--unidad">
          <span>Unidad</span>
          <select
            value={opciones.find((o) => o.valor.toLowerCase() === unidad.toLowerCase())?.valor ?? unidad}
            onChange={(e) => setUnidad(e.target.value)}
            disabled={sinUnidades}
            aria-describedby={sinUnidades || unidadHeredada ? "ayuda-unidad" : undefined}
            required
          >
            {sinUnidades && <option value="">Sin unidades</option>}
            {unidadHeredada && <option value={unidadHeredada}>{unidadHeredada} (sin factor)</option>}
            {opciones.map((o) => (
              <option key={o.valor} value={o.valor}>{o.etiqueta}</option>
            ))}
          </select>
        </label>
      </div>
      {sinUnidades && (
        <p id="ayuda-unidad" className="mensaje mensaje--aviso">
          Esta categoría todavía no tiene factores de emisión cargados, así que no se puede registrar actividad en ella.
        </p>
      )}
      {unidadHeredada && (
        <p id="ayuda-unidad" className="mensaje mensaje--aviso">
          La unidad «{unidadHeredada}» no coincide con ningún factor de esta categoría: el registro no se podrá calcular.
          Elige otra unidad para corregirlo.
        </p>
      )}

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
        <input value={documento} onChange={(e) => setDocumento(e.target.value)} placeholder="FAC-001" />
      </label>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {exito && (
        <p className="mensaje mensaje--ok" role="status">
          Registro agregado. Calcula el período para incluirlo en el total.
        </p>
      )}

      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando || sinUnidades}>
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
