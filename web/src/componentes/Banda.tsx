import type { CodigoAlcance, Resumen } from "../tipos";
import { ALCANCES, formatoPorcentaje, formatoTonelada } from "../formato";
import { t } from "../i18n";

const ORDEN: CodigoAlcance[] = ["1", "2", "3"];

export function Banda({ resumen }: { resumen: Resumen | null }) {
  const total = resumen?.totalTCo2e ?? 0;
  const partes = ORDEN.map((alcance) => ({
    alcance,
    t: resumen?.porAlcance.find((x) => x.alcance === alcance)?.tCo2e ?? 0,
  }));
  const descripcion = partes
    .map((p) => `${ALCANCES[p.alcance].nombre}: ${formatoTonelada(p.t)} tCO₂e`)
    .join(", ");

  return (
    <section className="total" aria-labelledby="titulo-total">
      <h2 id="titulo-total" className="total__titulo">{t("Emisiones totales del período")}</h2>
      <p className="total__cifra">
        {formatoTonelada(total)} <span className="total__unidad">tCO₂e</span>
      </p>

      {total > 0 ? (
        <div className="banda" role="img" aria-label={descripcion}>
          {partes
            .filter((p) => p.t > 0)
            .map((p) => (
              <div
                key={p.alcance}
                className="banda__tramo"
                style={{ flexGrow: p.t, background: ALCANCES[p.alcance].color }}
              />
            ))}
        </div>
      ) : (
        <p className="vacio">
          {t("Todavía no hay emisiones calculadas. Calcula el período para ver el total por alcance.")}
        </p>
      )}

      <ul className="leyenda">
        {partes.map((p) => (
          <li key={p.alcance} className="leyenda__item">
            <span className="leyenda__muestra" style={{ background: ALCANCES[p.alcance].color }} />
            <div>
              <strong>{ALCANCES[p.alcance].nombre}</strong>
              <span className="leyenda__detalle">{ALCANCES[p.alcance].detalle}</span>
            </div>
            <div className="leyenda__cifra">
              {formatoTonelada(p.t)} tCO₂e
              {total > 0 && <small>{formatoPorcentaje(p.t / total)}</small>}
            </div>
          </li>
        ))}
      </ul>
    </section>
  );
}
