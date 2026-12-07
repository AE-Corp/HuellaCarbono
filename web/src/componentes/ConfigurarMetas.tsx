import { useEffect, useState, type FormEvent } from "react";
import { api } from "../api";
import { ALCANCES } from "../formato";
import type { CodigoAlcance, Metas, Periodo } from "../tipos";
import { Dialogo } from "./Dialogo";
import { LOCALE, t, tj } from "../i18n";

const porcentaje = new Intl.NumberFormat(LOCALE, { maximumFractionDigits: 2 });

export const nombreAlcanceMeta = (alcance: CodigoAlcance | null) =>
  alcance === null ? t("el total de emisiones") : t("el {alcance}", { alcance: ALCANCES[alcance].nombre });

type Props = {
  abierto: boolean;
  periodos: Periodo[];
  onCerrar: () => void;
  // Tras cualquier cambio: el panel recarga la comparación.
  onCambio: () => void;
};

// Solo administradores: año base de la organización y metas de reducción respecto a él.
export function ConfigurarMetas({ abierto, periodos, onCerrar, onCambio }: Props) {
  const [datos, setDatos] = useState<Metas | null>(null);
  const [anioBase, setAnioBase] = useState("");
  const [alcance, setAlcance] = useState<"" | CodigoAlcance>("");
  const [anioObjetivo, setAnioObjetivo] = useState("");
  const [reduccion, setReduccion] = useState("");
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!abierto) return;
    let cancelado = false;
    api.metas()
      .then((m) => {
        if (cancelado) return;
        setDatos(m);
        setAnioBase(m.anioBase === null ? "" : String(m.anioBase));
        setAnioObjetivo(m.anioBase === null ? "" : String(Math.max(2030, m.anioBase + 5)));
        setError(null);
      })
      .catch((e) => { if (!cancelado) setError(e instanceof Error ? e.message : t("No se pudieron cargar las metas.")); });
    return () => { cancelado = true; };
  }, [abierto]);

  async function ejecutar(accion: () => Promise<unknown>) {
    setOcupado(true);
    setError(null);
    try {
      await accion();
      setDatos(await api.metas());
      onCambio();
      return true;
    } catch (e) {
      setError(e instanceof Error ? e.message : t("No se pudo guardar el cambio."));
      return false;
    } finally {
      setOcupado(false);
    }
  }

  async function agregarMeta(e: FormEvent) {
    e.preventDefault();
    const ok = await ejecutar(() =>
      api.crearMeta(alcance || null, Number(anioObjetivo), Number(reduccion.replace(",", "."))));
    if (ok) setReduccion("");
  }

  const anios = periodos.map((p) => p.anio).sort((a, b) => a - b);
  const baseCambiada = datos !== null && anioBase !== (datos.anioBase === null ? "" : String(datos.anioBase));

  return (
    <Dialogo abierto={abierto} onCerrar={onCerrar} variante="lateral" titulo={t("Año base y metas")}
      descripcion={t("Las metas se miden contra las emisiones calculadas del año base.")}>
      {datos === null ? (
        error ? <p className="mensaje mensaje--error" role="alert">{error}</p> : <p className="vacio">{t("Cargando…")}</p>
      ) : (
        <div className="metas-config">
          {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}

          <section className="metas-config__bloque" aria-labelledby="titulo-anio-base">
            <h3 id="titulo-anio-base" className="metas-config__titulo">{t("Año base")}</h3>
            <div className="metas-config__fila">
              <label className="campo">
                <span>{t("Año")}</span>
                <select value={anioBase} onChange={(e) => setAnioBase(e.target.value)} disabled={ocupado}>
                  <option value="">{t("Sin año base")}</option>
                  {anios.map((a) => <option key={a} value={a}>{a}</option>)}
                </select>
              </label>
              <button type="button" className="boton boton--secundario" disabled={ocupado || !baseCambiada}
                onClick={() => ejecutar(() => api.cambiarAnioBase(anioBase === "" ? null : Number(anioBase)))}>
                {t("Guardar año base")}
              </button>
            </div>
            <p className="ayuda">
              {t("Solo se puede elegir un año con período. Para moverlo después de una meta, elimina antes esa meta.")}
            </p>
          </section>

          <section className="metas-config__bloque" aria-labelledby="titulo-metas">
            <h3 id="titulo-metas" className="metas-config__titulo">{t("Metas de reducción")}</h3>
            {datos.metas.length === 0 ? (
              <p className="vacio">{t("Todavía no hay metas.")}</p>
            ) : (
              <ul className="metas-config__lista">
                {datos.metas.map((m) => (
                  <li key={m.id}>
                    <span>
                      {tj("Reducir {porcentaje} {alcance} al {anio}", {
                        porcentaje: <strong>{porcentaje.format(m.porcentaje)} %</strong>,
                        alcance: nombreAlcanceMeta(m.alcance), anio: <strong>{m.anioObjetivo}</strong>,
                      })}
                    </span>
                    <button type="button" className="boton boton--chico boton--secundario boton--peligro-suave"
                      disabled={ocupado} onClick={() => ejecutar(() => api.eliminarMeta(m.id))}
                      aria-label={t("Eliminar la meta de {alcance} al {anio}", { alcance: nombreAlcanceMeta(m.alcance), anio: m.anioObjetivo })}>
                      {t("Eliminar")}
                    </button>
                  </li>
                ))}
              </ul>
            )}

            {datos.anioBase === null ? (
              <p className="ayuda">{t("Define el año base para agregar metas.")}</p>
            ) : (
              <form className="metas-config__nueva" onSubmit={agregarMeta}>
                <label className="campo">
                  <span>{t("Alcance")}</span>
                  <select value={alcance} onChange={(e) => setAlcance(e.target.value as "" | CodigoAlcance)}>
                    <option value="">{t("Total de emisiones")}</option>
                    {(["1", "2", "3"] as const).map((a) => <option key={a} value={a}>{ALCANCES[a].nombre}</option>)}
                  </select>
                </label>
                <label className="campo">
                  <span>{t("Año objetivo")}</span>
                  <input type="number" inputMode="numeric" min={datos.anioBase + 1} max={2100} required
                    value={anioObjetivo} onChange={(e) => setAnioObjetivo(e.target.value)} />
                </label>
                <label className="campo">
                  <span>{t("Reducción (%)")}</span>
                  <input type="text" inputMode="decimal" required placeholder={t("Ej.: 42")} pattern="\d{1,3}([.,]\d{1,2})?"
                    value={reduccion} onChange={(e) => setReduccion(e.target.value)} />
                </label>
                <button type="submit" className="boton" disabled={ocupado}>{t("Agregar meta")}</button>
              </form>
            )}
          </section>
        </div>
      )}
    </Dialogo>
  );
}
