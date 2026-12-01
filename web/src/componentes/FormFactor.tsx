import { useState, type FormEvent } from "react";
import { api } from "../api";
import { ALCANCES, isoDesdeFechaCorta, mascaraFechaCorta } from "../formato";
import type { Categoria, CodigoAlcance } from "../tipos";

// Unidades en que puede expresarse un factor (las mismas que acepta la API).
const UNIDADES: [string, string][] = [
  ["l", "l (litros)"], ["gal", "gal (galones)"], ["m3", "m³"], ["kwh", "kWh"], ["mwh", "MWh"], ["gj", "GJ"],
  ["mmbtu", "MMBtu"], ["km", "km"], ["mi", "mi (millas)"], ["kg", "kg"], ["t", "t (toneladas)"],
  ["lb", "lb (libras)"], ["usd", "USD"],
];

const ALCANCES_ORDEN: CodigoAlcance[] = ["1", "2", "3"];

type Props = {
  categorias: Categoria[];
  // Regiones de las instalaciones de la organización: se sugieren al escribir la región.
  regiones: string[];
  onCreado: () => void;
  onCancelar: () => void;
};

export function FormFactor({ categorias, regiones, onCreado, onCancelar }: Props) {
  const anio = new Date().getFullYear();
  const [categoriaId, setCategoriaId] = useState(String(categorias[0]?.id ?? ""));
  const [descripcion, setDescripcion] = useState("");
  const [kg, setKg] = useState("");
  const [unidad, setUnidad] = useState("kwh");
  const [region, setRegion] = useState("");
  const [desde, setDesde] = useState(`01/01/${String(anio).slice(2)}`);
  const [hasta, setHasta] = useState("");
  const [fuente, setFuente] = useState("");
  const [fuenteAnio, setFuenteAnio] = useState(String(anio));
  const [fuenteUrl, setFuenteUrl] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);

  const etiquetaUnidad = UNIDADES.find(([v]) => v === unidad)?.[1] ?? unidad;

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);

    const valor = Number(kg.replace(",", "."));
    if (!Number.isFinite(valor) || valor <= 0) {
      setError("El factor debe ser un número mayor que cero.");
      return;
    }
    const isoDesde = isoDesdeFechaCorta(desde);
    const isoHasta = hasta ? isoDesdeFechaCorta(hasta) : null;
    if (!isoDesde || (hasta && !isoHasta)) {
      setError("Escribe las fechas como dd/mm/aa, por ejemplo 01/01/26.");
      return;
    }
    if (isoHasta && isoHasta < isoDesde) {
      setError("La fecha de término no puede ser anterior a la de inicio.");
      return;
    }

    setEnviando(true);
    try {
      await api.crearFactor({
        categoriaId: Number(categoriaId),
        descripcion: descripcion.trim(),
        region: region.trim() || null,
        unidad,
        kgCo2e: valor,
        vigenteDesde: isoDesde,
        vigenteHasta: isoHasta,
        fuente: fuente.trim(),
        fuenteAnio: Number(fuenteAnio),
        fuenteUrl: fuenteUrl.trim() || null,
      });
      onCreado();
    } catch (err) {
      setError(err instanceof Error ? err.message : "No se pudo guardar el factor.");
    } finally {
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <label className="campo">
        <span>Categoría</span>
        <select value={categoriaId} onChange={(e) => setCategoriaId(e.target.value)} required>
          {ALCANCES_ORDEN.map((a) => {
            const delAlcance = categorias.filter((c) => c.alcance === a);
            return delAlcance.length === 0 ? null : (
              <optgroup key={a} label={ALCANCES[a].nombre}>
                {delAlcance.map((c) => <option key={c.id} value={c.id}>{c.nombre}</option>)}
              </optgroup>
            );
          })}
        </select>
      </label>

      <label className="campo">
        <span>Descripción</span>
        <input value={descripcion} onChange={(e) => setDescripcion(e.target.value)} required minLength={2} maxLength={200}
          placeholder="Electricidad de nuestro proveedor, contrato 2026" />
      </label>

      <div className="campo-par campo-par--cantidad">
        <label className="campo">
          <span>Factor (kg CO₂e por unidad)</span>
          <input inputMode="decimal" value={kg} onChange={(e) => setKg(e.target.value)} required placeholder="0,25"
            aria-describedby="ayuda-factor" />
        </label>
        <label className="campo campo--unidad">
          <span>Unidad</span>
          <select value={unidad} onChange={(e) => setUnidad(e.target.value)}>
            {UNIDADES.map(([v, t]) => <option key={v} value={v}>{t}</option>)}
          </select>
        </label>
      </div>
      <small id="ayuda-factor" className="ayuda">
        Cuántos kg de CO₂e se emiten por cada {etiquetaUnidad} de actividad. Usa el total en CO₂e: el factor no se
        vuelve a convertir con el potencial de calentamiento.
      </small>

      <label className="campo">
        <span>Región (opcional)</span>
        <input value={region} onChange={(e) => setRegion(e.target.value.toUpperCase())} maxLength={20}
          list="regiones-org" placeholder="Todas las instalaciones" aria-describedby="ayuda-region" />
        <datalist id="regiones-org">
          {regiones.map((r) => <option key={r} value={r} />)}
        </datalist>
        <small id="ayuda-region" className="ayuda">
          Déjala vacía para aplicarlo a todas tus instalaciones, o indica la región de las instalaciones a las que corresponde.
        </small>
      </label>

      <div className="campo-par">
        <label className="campo">
          <span>Vigente desde</span>
          <input inputMode="numeric" placeholder="dd/mm/aa" maxLength={8} required value={desde}
            onChange={(e) => setDesde(mascaraFechaCorta(e.target.value))} />
        </label>
        <label className="campo">
          <span>Hasta (opcional)</span>
          <input inputMode="numeric" placeholder="Sin término" maxLength={8} value={hasta}
            onChange={(e) => setHasta(mascaraFechaCorta(e.target.value))} />
        </label>
      </div>

      <fieldset className="grupo">
        <legend>Fuente del factor</legend>
        <div className="campo-par campo-par--cantidad">
          <label className="campo">
            <span>Nombre</span>
            <input value={fuente} onChange={(e) => setFuente(e.target.value)} required minLength={2} maxLength={150}
              placeholder="Certificado del proveedor eléctrico" />
          </label>
          <label className="campo">
            <span>Año</span>
            <input type="number" inputMode="numeric" min={1990} max={anio + 1} required value={fuenteAnio}
              onChange={(e) => setFuenteAnio(e.target.value)} />
          </label>
        </div>
        <label className="campo">
          <span>Enlace (opcional)</span>
          <input type="url" value={fuenteUrl} onChange={(e) => setFuenteUrl(e.target.value)} maxLength={500}
            placeholder="https://" />
        </label>
      </fieldset>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}

      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando}>
          {enviando ? "Guardando…" : "Agregar factor"}
        </button>
        <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>
          Cancelar
        </button>
      </div>
    </form>
  );
}
