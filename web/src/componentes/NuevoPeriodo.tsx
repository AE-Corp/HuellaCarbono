import { useState, type FormEvent } from "react";
import { api } from "../api";
import type { Periodo } from "../tipos";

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
  const [abierto, setAbierto] = useState(abiertoAlInicio);
  const [anio, setAnio] = useState(() => String(sugerirAnio(existentes)));
  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const maximo = new Date().getFullYear() + 1;

  if (!abierto) {
    return (
      <button className="boton boton--secundario" type="button"
        onClick={() => { setAnio(String(sugerirAnio(existentes))); setError(null); setAbierto(true); }}>
        Nuevo período
      </button>
    );
  }

  async function crear(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setEnviando(true);
    try {
      const periodo = await api.crearPeriodo(Number(anio));
      setAbierto(abiertoAlInicio);
      onCreado(periodo);
    } catch (err) {
      setError(err instanceof Error ? err.message : "No se pudo crear el período.");
    } finally {
      setEnviando(false);
    }
  }

  return (
    <form className="nuevo-periodo" onSubmit={crear} aria-label="Crear período">
      <label className="campo nuevo-periodo__anio">
        <span>Año del período</span>
        <input type="number" inputMode="numeric" min={ANIO_MINIMO} max={maximo} required
          value={anio} onChange={(e) => setAnio(e.target.value)} />
      </label>
      <button className="boton" type="submit" disabled={enviando}>
        {enviando ? "Creando…" : "Crear período"}
      </button>
      {!abiertoAlInicio && (
        <button className="boton boton--secundario" type="button" onClick={() => setAbierto(false)} disabled={enviando}>
          Cancelar
        </button>
      )}
      {error && <p className="mensaje mensaje--error nuevo-periodo__error" role="alert">{error}</p>}
    </form>
  );
}
