import { useState, type FormEvent } from "react";
import { api } from "../api";
import { ALCANCES, formatoFechaCorta, isoDesdeFechaCorta, mascaraFechaCorta } from "../formato";
import type { Categoria, CodigoAlcance, FactorEmision } from "../tipos";
import { t } from "../i18n";

// Unidades en que puede expresarse un factor (las mismas que acepta la API).
const UNIDADES: [string, string][] = [
  ["l", t("l (litros)")], ["gal", t("gal (galones)")], ["m3", "m³"], ["kwh", "kWh"], ["mwh", "MWh"], ["gj", "GJ"],
  ["mmbtu", "MMBtu"], ["km", "km"], ["mi", t("mi (millas)")], ["kg", "kg"], ["t", t("t (toneladas)")],
  ["lb", t("lb (libras)")], ["usd", "USD"],
];

const ALCANCES_ORDEN: CodigoAlcance[] = ["1", "2", "3"];

type Props = {
  categorias: Categoria[];
  // Regiones de las instalaciones de la organización: se sugieren al escribir la región.
  regiones: string[];
  // Con un factor, el formulario lo edita; sin él, crea uno nuevo.
  factor?: FactorEmision;
  // calculosAnulados: solo al editar, cuántos cálculos de períodos abiertos quedaron por recalcular.
  onListo: (calculosAnulados?: number) => void;
  onCancelar: () => void;
};

export function FormFactor({ categorias, regiones, factor, onListo, onCancelar }: Props) {
  const anio = new Date().getFullYear();
  const [categoriaId, setCategoriaId] = useState(String(factor?.categoriaId ?? categorias[0]?.id ?? ""));
  const [descripcion, setDescripcion] = useState(factor?.descripcion ?? "");
  const [kg, setKg] = useState(factor ? String(factor.kgCo2e).replace(".", ",") : "");
  const [unidad, setUnidad] = useState(factor?.unidad.toLowerCase() ?? "kwh");
  const [region, setRegion] = useState(factor?.region ?? "");
  const [desde, setDesde] = useState(factor ? formatoFechaCorta(factor.vigenteDesde) : `01/01/${String(anio).slice(2)}`);
  const [hasta, setHasta] = useState(factor?.vigenteHasta ? formatoFechaCorta(factor.vigenteHasta) : "");
  const [fuente, setFuente] = useState(factor?.fuente ?? "");
  const [fuenteAnio, setFuenteAnio] = useState(String(factor?.fuenteAnio ?? anio));
  const [fuenteUrl, setFuenteUrl] = useState(factor?.fuenteUrl ?? "");
  const [error, setError] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);

  const etiquetaUnidad = UNIDADES.find(([v]) => v === unidad)?.[1] ?? unidad;

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);

    const valor = Number(kg.replace(",", "."));
    if (!Number.isFinite(valor) || valor <= 0) {
      setError(t("El factor debe ser un número mayor que cero."));
      return;
    }
    const isoDesde = isoDesdeFechaCorta(desde);
    const isoHasta = hasta ? isoDesdeFechaCorta(hasta) : null;
    if (!isoDesde || (hasta && !isoHasta)) {
      setError(t("Escribe las fechas como dd/mm/aa, por ejemplo 01/01/26."));
      return;
    }
    if (isoHasta && isoHasta < isoDesde) {
      setError(t("La fecha de término no puede ser anterior a la de inicio."));
      return;
    }

    setEnviando(true);
    try {
      const datos = {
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
      };
      if (factor) onListo((await api.editarFactor(factor.id, datos)).calculosAnulados);
      else {
        await api.crearFactor(datos);
        onListo();
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : t("No se pudo guardar el factor."));
    } finally {
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <label className="campo">
        <span>{t("Categoría")}</span>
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
        <span>{t("Descripción")}</span>
        <input value={descripcion} onChange={(e) => setDescripcion(e.target.value)} required minLength={2} maxLength={200}
          placeholder={t("Electricidad de nuestro proveedor, contrato 2026")} />
      </label>

      <div className="campo-par campo-par--cantidad">
        <label className="campo">
          <span>{t("Factor (kg CO₂e por unidad)")}</span>
          <input inputMode="decimal" value={kg} onChange={(e) => setKg(e.target.value)} required placeholder="0,25"
            aria-describedby="ayuda-factor" />
        </label>
        <label className="campo campo--unidad">
          <span>{t("Unidad")}</span>
          <select value={unidad} onChange={(e) => setUnidad(e.target.value)}>
            {UNIDADES.map(([v, etiqueta]) => <option key={v} value={v}>{etiqueta}</option>)}
          </select>
        </label>
      </div>
      <small id="ayuda-factor" className="ayuda">
        {t("Cuántos kg de CO₂e se emiten por cada {unidad} de actividad. Usa el total en CO₂e: el factor no se vuelve a convertir con el potencial de calentamiento.", { unidad: etiquetaUnidad })}
      </small>

      <label className="campo">
        <span>{t("Región (opcional)")}</span>
        <input value={region} onChange={(e) => setRegion(e.target.value.toUpperCase())} maxLength={20}
          list="regiones-org" placeholder={t("Todas las instalaciones")} aria-describedby="ayuda-region" />
        <datalist id="regiones-org">
          {regiones.map((r) => <option key={r} value={r} />)}
        </datalist>
        <small id="ayuda-region" className="ayuda">
          {t("Déjala vacía para aplicarlo a todas tus instalaciones, o indica la región de las instalaciones a las que corresponde.")}
        </small>
      </label>

      <div className="campo-par">
        <label className="campo">
          <span>{t("Vigente desde")}</span>
          <input inputMode="numeric" placeholder={t("dd/mm/aa")} maxLength={8} required value={desde}
            onChange={(e) => setDesde(mascaraFechaCorta(e.target.value))} />
        </label>
        <label className="campo">
          <span>{t("Hasta (opcional)")}</span>
          <input inputMode="numeric" placeholder={t("Sin término")} maxLength={8} value={hasta}
            onChange={(e) => setHasta(mascaraFechaCorta(e.target.value))} />
        </label>
      </div>

      <fieldset className="grupo">
        <legend>{t("Fuente del factor")}</legend>
        <div className="campo-par campo-par--cantidad">
          <label className="campo">
            <span>{t("Nombre")}</span>
            <input value={fuente} onChange={(e) => setFuente(e.target.value)} required minLength={2} maxLength={150}
              placeholder={t("Certificado del proveedor eléctrico")} />
          </label>
          <label className="campo">
            <span>{t("Año")}</span>
            <input type="number" inputMode="numeric" min={1990} max={anio + 1} required value={fuenteAnio}
              onChange={(e) => setFuenteAnio(e.target.value)} />
          </label>
        </div>
        <label className="campo">
          <span>{t("Enlace (opcional)")}</span>
          <input type="url" value={fuenteUrl} onChange={(e) => setFuenteUrl(e.target.value)} maxLength={500}
            placeholder="https://" />
        </label>
      </fieldset>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}

      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando}>
          {enviando ? t("Guardando…") : factor ? t("Guardar cambios") : t("Agregar factor")}
        </button>
        <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>
          {t("Cancelar")}
        </button>
      </div>
    </form>
  );
}
