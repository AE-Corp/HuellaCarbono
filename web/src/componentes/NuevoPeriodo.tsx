import { useState, type FormEvent } from "react";
import { api } from "../api";
import type { Periodo } from "../tipos";
import { Dialogo } from "./Dialogo";
import { Icono } from "./Icono";
import { t } from "../i18n";

const ANIO_MINIMO = 1990;

// Sugiere el año que más probablemente se quiere crear: primero el anterior (el que se reporta),
// luego el actual, el siguiente y hacia atrás.
function sugerirAnio(existentes: number[]): number {
  const actual = new Date().getFullYear();
  const candidatos = [actual - 1, actual, actual + 1];
  for (let a = actual - 2; a >= ANIO_MINIMO; a--) candidatos.push(a);
  return candidatos.find((a) => !existentes.includes(a)) ?? actual;
}

type Props = {
  existentes: number[];
  onCreado: (periodo: Periodo) => void;
  abiertoAlInicio?: boolean;
};

// Solo para administradores: crea el período de un año.
export function NuevoPeriodo({ existentes, onCreado, abiertoAlInicio = false }: Props) {
  const [abierto, setAbierto] = useState(false);
  const [anio, setAnio] = useState(() => String(sugerirAnio(existentes)));
  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const maximo = new Date().getFullYear() + 1;

  async function crear(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setEnviando(true);
    try {
      const periodo = await api.crearPeriodo(Number(anio));
      setAbierto(false);
      onCreado(periodo);
    } catch (err) {
      setError(err instanceof Error ? err.message : t("No se pudo crear el período."));
    } finally {
      setEnviando(false);
    }
  }

  const formulario = (
    <form className="nuevo-periodo" onSubmit={crear} aria-label={t("Crear período")}>
      <label className="campo nuevo-periodo__anio">
        <span>{t("Año del período")}</span>
        <input type="number" inputMode="numeric" min={ANIO_MINIMO} max={maximo} required
          value={anio} onChange={(e) => setAnio(e.target.value)} />
      </label>
      <button className="boton" type="submit" disabled={enviando}>
        {enviando ? t("Creando…") : t("Crear período")}
      </button>
      {error && <p className="mensaje mensaje--error nuevo-periodo__error" role="alert">{error}</p>}
    </form>
  );

  // Sin períodos, el formulario se muestra directo en la página.
  if (abiertoAlInicio) return formulario;

  return (
    <>
      <button className="boton boton--secundario" type="button"
        onClick={() => { setAnio(String(sugerirAnio(existentes))); setError(null); setAbierto(true); }}>
        <Icono nombre="mas" />
        {t("Nuevo período")}
      </button>
      <Dialogo abierto={abierto} onCerrar={() => setAbierto(false)} titulo={t("Nuevo período")}
        descripcion={t("Cada inventario corresponde a un año de reporte.")}>
        {formulario}
      </Dialogo>
    </>
  );
}
