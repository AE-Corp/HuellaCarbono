import { ALCANCES, formatoTonelada } from "../formato";
import type { AvanceMeta, ComparacionAnioBase } from "../tipos";
import { nombreAlcanceMeta } from "./ConfigurarMetas";

const unDecimal = new Intl.NumberFormat("es-CL", { minimumFractionDigits: 1, maximumFractionDigits: 1 });
const hasta2 = new Intl.NumberFormat("es-CL", { maximumFractionDigits: 2 });

// −0,1 → "−10,0 %"; +0,05 → "+5,0 %".
const variacionTexto = (f: number) => `${f > 0 ? "+" : f < 0 ? "−" : ""}${unDecimal.format(Math.abs(f) * 100)} %`;

// 0,1 → "Reducido 10,0 %"; −0,05 → "Subieron 5,0 %".
const reducidoTexto = (r: number | null) =>
  r === null ? "Reducido —" : r >= 0 ? `Reducido ${unDecimal.format(r * 100)} %` : `Subieron ${unDecimal.format(-r * 100)} %`;

function Variacion({ fraccion }: { fraccion: number | null }) {
  if (fraccion === null) return <span className="base__variacion">Sin datos para comparar</span>;
  const sentido = fraccion < 0 ? "baja" : fraccion > 0 ? "sube" : "igual";
  return (
    <span className={`base__variacion base__variacion--${sentido}`}>
      {fraccion < 0 ? "▼" : fraccion > 0 ? "▲" : "="} {variacionTexto(fraccion)}
    </span>
  );
}

function EstadoMeta({ meta }: { meta: AvanceMeta }) {
  if (meta.enCamino === null) return <span className="estado">Sin evaluar</span>;
  return meta.enCamino
    ? <span className="estado estado--ok">✓ En camino</span>
    : <span className="estado estado--alerta">! Fuera de trayectoria</span>;
}

// Barra de avance: 0 % a la izquierda, la reducción de la meta a la derecha. La marca indica cuánto debería
// llevarse reducido este año según la trayectoria lineal.
function AvanceBarra({ meta }: { meta: AvanceMeta }) {
  const objetivo = meta.porcentaje / 100;
  const logrado = Math.min(1, Math.max(0, (meta.reduccion ?? 0) / objetivo));
  const esperado = meta.esperadoTCo2e !== null && meta.baseTCo2e > 0
    ? Math.min(1, Math.max(0, (meta.baseTCo2e - meta.esperadoTCo2e) / meta.baseTCo2e / objetivo))
    : null;
  return (
    <div className="meta__pista" aria-hidden="true">
      <div className={`meta__barra ${meta.enCamino === false ? "meta__barra--alerta" : ""}`}
        style={{ width: `${logrado * 100}%` }} />
      {esperado !== null && <span className="meta__esperado" style={{ left: `${esperado * 100}%` }} />}
    </div>
  );
}

type Props = { comparacion: ComparacionAnioBase; esAdmin: boolean; onConfigurar: () => void };

export function FrenteAnioBase({ comparacion: c, esAdmin, onConfigurar }: Props) {
  const esElBase = c.anioBase === c.anio;
  return (
    <section className="tarjeta analisis__panel analisis__panel--ancho" aria-labelledby="titulo-base">
      <div className="analisis__cabecera">
        <div>
          <h2 id="titulo-base" className="seccion__titulo">
            {c.anioBase === null ? "Año base y metas" : `Frente al año base ${c.anioBase}`}
          </h2>
          <p className="analisis__nota">
            {c.anioBase === null
              ? "Sin año base no hay con qué comparar ni metas que seguir."
              : esElBase
                ? "Este período es el año base: los demás se comparan con él."
                : "Variación de las emisiones calculadas y avance de cada meta según una trayectoria lineal."}
          </p>
        </div>
        {esAdmin && (
          <button type="button" className="boton boton--chico boton--secundario" onClick={onConfigurar}>
            {c.anioBase === null ? "Definir año base" : "Configurar metas"}
          </button>
        )}
      </div>

      {c.base && c.variacion && !esElBase && (
        <div className="base">
          <dl className="base__cifras">
            <div>
              <dt>{c.anioBase}</dt>
              <dd>{formatoTonelada(c.base.totalTCo2e)} <small>tCO₂e</small></dd>
            </div>
            <div>
              <dt>{c.anio}</dt>
              <dd>{formatoTonelada(c.actual.totalTCo2e)} <small>tCO₂e</small></dd>
            </div>
            <div>
              <dt>Variación</dt>
              <dd><Variacion fraccion={c.variacion.total} /></dd>
            </div>
          </dl>
          <ul className="base__alcances">
            {c.variacion.porAlcance.map((v) => (
              <li key={v.alcance}>
                <span className="leyenda__muestra" style={{ background: ALCANCES[v.alcance].color }} />
                {ALCANCES[v.alcance].nombre}
                <Variacion fraccion={v.fraccion} />
              </li>
            ))}
          </ul>
        </div>
      )}

      {c.anioBase !== null && (
        c.metas.length === 0 ? (
          <p className="vacio">
            No hay metas de reducción.{esAdmin ? " Agrega una con «Configurar metas»." : ""}
          </p>
        ) : (
          <ul className="metas">
            {c.metas.map((m) => (
              <li key={m.id} className="meta">
                <div className="meta__cabecera">
                  <span>
                    Reducir <strong>{hasta2.format(m.porcentaje)} %</strong> {nombreAlcanceMeta(m.alcance)} al{" "}
                    <strong>{m.anioObjetivo}</strong>
                  </span>
                  {!esElBase && <EstadoMeta meta={m} />}
                </div>
                {!esElBase && <AvanceBarra meta={m} />}
                <p className="meta__detalle">
                  {m.baseTCo2e === 0 ? (
                    `El año base no tiene emisiones calculadas en ${nombreAlcanceMeta(m.alcance)}.`
                  ) : esElBase ? (
                    `Base ${formatoTonelada(m.baseTCo2e)} t → meta ${formatoTonelada(m.objetivoTCo2e)} t.`
                  ) : (
                    <>
                      {reducidoTexto(m.reduccion)}
                      {" · "}{c.anio}: {formatoTonelada(m.actualTCo2e)} t
                      {m.esperadoTCo2e !== null && <> · esperado como máximo {formatoTonelada(m.esperadoTCo2e)} t</>}
                      {" · "}meta {formatoTonelada(m.objetivoTCo2e)} t
                    </>
                  )}
                </p>
              </li>
            ))}
          </ul>
        )
      )}
    </section>
  );
}
