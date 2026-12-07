import { useEffect, useRef, useState, type FormEvent } from "react";
import { api, ErrorApi } from "../api";
import { ALCANCES, formatoFecha } from "../formato";
import type { Categoria, CodigoAlcance, Instalacion, Periodo, Registro, UnidadesAplicables } from "../tipos";
import { t } from "../i18n";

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
  l: { valor: "l", etiqueta: t("l (litros)") },
  gal: { valor: "gal", etiqueta: t("gal (galones)") },
  m3: { valor: "m3", etiqueta: "m³" },
  kwh: { valor: "kWh", etiqueta: "kWh" },
  mwh: { valor: "MWh", etiqueta: "MWh" },
  gj: { valor: "GJ", etiqueta: "GJ" },
  mmbtu: { valor: "MMBtu", etiqueta: t("MMBtu (millones de BTU)") },
  km: { valor: "km", etiqueta: "km" },
  mi: { valor: "mi", etiqueta: t("mi (millas)") },
  kg: { valor: "kg", etiqueta: "kg" },
  t: { valor: "t", etiqueta: t("t (toneladas)") },
  lb: { valor: "lb", etiqueta: t("lb (libras)") },
  usd: { valor: "usd", etiqueta: "USD" },
};

const opcionDe = (codigo: string) => UNIDADES[codigo] ?? { valor: codigo, etiqueta: codigo };
const mismaUnidad = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();

export function FormRegistro({
  periodo, instalaciones, categorias, onCreado, registro, onEditado, onCancelar,
}: Props) {
  const [instalacionId, setInstalacionId] = useState(String(registro?.instalacionId ?? instalaciones[0]?.id ?? ""));
  const [categoriaId, setCategoriaId] = useState(String(registro?.categoriaId ?? categorias[0]?.id ?? ""));
  const [cantidad, setCantidad] = useState(registro ? String(registro.cantidad) : "");
  const [unidad, setUnidad] = useState(registro?.unidad ?? "");
  // Unidades con las que el registro encontrará factor al calcular (null mientras se consultan).
  const [aplicables, setAplicables] = useState<UnidadesAplicables | null>(null);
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

  // Las unidades dependen de la categoría, de la región de la instalación y de la fecha de inicio,
  // con las mismas reglas que usa el cálculo para elegir el factor.
  useEffect(() => {
    if (!categoriaId || !instalacionId || !fechaInicio) return;
    let cancelado = false;
    setAplicables(null);
    api.unidadesAplicables(Number(categoriaId), Number(instalacionId), fechaInicio)
      .then((res) => {
        if (cancelado) return;
        setAplicables(res);
        const opciones = res.unidades.map(opcionDe);
        // Si la unidad elegida ya no aplica, se pasa a la primera que sí. Al editar, la unidad original
        // del registro se conserva (se muestra con aviso) hasta que la persona elija otra.
        setUnidad((actual) =>
          opciones.some((o) => mismaUnidad(o.valor, actual)) || (registro && actual === registro.unidad)
            ? actual
            : (opciones[0]?.valor ?? ""));
      })
      .catch(() => {
        if (!cancelado) setAplicables({ unidades: [], motivo: null, region: null, error: true });
      });
    return () => {
      cancelado = true;
    };
  }, [categoriaId, instalacionId, fechaInicio, registro]);

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setExito(false);

    const valor = Number(cantidad.replace(",", "."));
    if (!Number.isFinite(valor) || valor <= 0) {
      setError(t("La cantidad debe ser un número mayor que cero."));
      return;
    }
    if (fechaFin < fechaInicio) {
      setError(t("La fecha de término no puede ser anterior a la de inicio."));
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
          ? t("No se pudo conectar con la API.")
          : err instanceof Error
            ? err.message
            : t("No se pudo guardar el registro."),
      );
    } finally {
      setEnviando(false);
    }
  }

  const alcances: CodigoAlcance[] = ["1", "2", "3"];

  const cargandoUnidades = aplicables === null;
  const opciones = (aplicables?.unidades ?? []).map(opcionDe);
  // Al editar un registro cuya unidad no encuentra factor, se muestra igual para no cambiarla sin aviso.
  const unidadHeredada =
    registro && !cargandoUnidades && unidad === registro.unidad && !opciones.some((o) => mismaUnidad(o.valor, unidad))
      ? unidad
      : null;
  const sinUnidades = !cargandoUnidades && opciones.length === 0 && unidadHeredada === null;

  const motivoSinFactor =
    aplicables?.error ? t("No se pudieron consultar las unidades. Recarga la página e inténtalo de nuevo.")
    : aplicables?.motivo === "categoria" ? t("Esta categoría todavía no tiene factores de emisión cargados.")
    : aplicables?.motivo === "region"
      ? (aplicables.region
        ? t("No hay factores de esta categoría para la región de la instalación ({region}).", { region: aplicables.region })
        : t("No hay factores de esta categoría para la región de la instalación."))
    : aplicables?.motivo === "fecha" ? t("Ningún factor de esta categoría está vigente al {fecha}.", { fecha: formatoFecha(fechaInicio) })
    : null;

  return (
    <form className="formulario" onSubmit={enviar} ref={formRef}>
      <label className="campo">
        <span>{t("Instalación")}</span>
        <select value={instalacionId} onChange={(e) => setInstalacionId(e.target.value)} required>
          {instalaciones.map((i) => (
            <option key={i.id} value={i.id}>{i.nombre}</option>
          ))}
        </select>
      </label>

      <label className="campo">
        <span>{t("Categoría")}</span>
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

      <div className="campo-par campo-par--cantidad">
        <label className="campo">
          <span>{t("Cantidad")}</span>
          <input
            inputMode="decimal"
            value={cantidad}
            onChange={(e) => setCantidad(e.target.value)}
            placeholder="1000"
            required
          />
        </label>
        <label className="campo campo--unidad">
          <span>{t("Unidad")}</span>
          <select
            value={opciones.find((o) => mismaUnidad(o.valor, unidad))?.valor ?? unidad}
            onChange={(e) => setUnidad(e.target.value)}
            disabled={sinUnidades || cargandoUnidades}
            aria-describedby={sinUnidades || unidadHeredada ? "ayuda-unidad" : undefined}
            required
          >
            {cargandoUnidades && <option value={unidad}>…</option>}
            {sinUnidades && <option value="">{t("Sin unidades")}</option>}
            {unidadHeredada && <option value={unidadHeredada}>{t("{unidad} (sin factor)", { unidad: unidadHeredada })}</option>}
            {opciones.map((o) => (
              <option key={o.valor} value={o.valor}>{o.etiqueta}</option>
            ))}
          </select>
        </label>
      </div>
      {sinUnidades && (
        <p id="ayuda-unidad" className="mensaje mensaje--aviso">
          {motivoSinFactor} {t("Sin un factor aplicable el registro no se podría calcular.")}
        </p>
      )}
      {unidadHeredada && (
        <p id="ayuda-unidad" className="mensaje mensaje--aviso">
          {t("La unidad «{unidad}» no encuentra un factor aplicable (categoría, región o fecha): el registro no se podrá calcular. Elige otra unidad para corregirlo.", { unidad: unidadHeredada })}
        </p>
      )}

      <div className="campo-par">
        <label className="campo">
          <span>{t("Desde")}</span>
          <input type="date" value={fechaInicio} onChange={(e) => setFechaInicio(e.target.value)} required />
        </label>
        <label className="campo">
          <span>{t("Hasta")}</span>
          <input type="date" value={fechaFin} onChange={(e) => setFechaFin(e.target.value)} required />
        </label>
      </div>

      <label className="campo">
        <span>{t("Número de factura o documento")}</span>
        <input value={documento} onChange={(e) => setDocumento(e.target.value)} placeholder="FAC-005" maxLength={100}
          aria-describedby="ayuda-documento" />
        <small id="ayuda-documento" className="ayuda">{t("Cada factura se registra una sola vez en tu organización.")}</small>
      </label>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {exito && (
        <p className="mensaje mensaje--ok" role="status">
          {t("Registro agregado. Calcula el período para incluirlo en el total.")}
        </p>
      )}

      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando || sinUnidades || cargandoUnidades}>
          {enviando ? t("Guardando…") : registro ? t("Guardar cambios") : t("Agregar registro")}
        </button>
        {onCancelar && (
          <button
            className="boton boton--secundario"
            type="button"
            onClick={onCancelar}
            disabled={enviando}
          >
            {registro ? t("Cancelar") : t("Cerrar")}
          </button>
        )}
      </div>
    </form>
  );
}
