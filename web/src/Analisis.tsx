import { useEffect, useState } from "react";
import { api, ErrorApi } from "./api";
import { ConfigurarMetas } from "./componentes/ConfigurarMetas";
import { FrenteAnioBase } from "./componentes/FrenteAnioBase";
import { Marco } from "./componentes/Marco";
import { ALCANCES, formatoPorcentaje, formatoTonelada } from "./formato";
import { useSesion } from "./sesion";
import type {
  CodigoAlcance, ComparacionAnioBase, PanelCategorias, PanelInstalaciones, Periodo, SerieMensual, TotalesAlcance,
} from "./tipos";
import { LOCALE, t, tj, tn } from "./i18n";

const ORDEN: CodigoAlcance[] = ["1", "2", "3"];

const nombreMes = new Intl.DateTimeFormat(LOCALE, { month: "short", timeZone: "UTC" });
const nombreMesLargo = new Intl.DateTimeFormat(LOCALE, { month: "long", year: "numeric", timeZone: "UTC" });
const fechaMes = (mes: string) => new Date(`${mes}-01T00:00:00Z`);

const tDe = (porAlcance: TotalesAlcance, alcance: CodigoAlcance) =>
  porAlcance.find((a) => a.alcance === alcance)?.tCo2e ?? 0;

// Máximo "redondo" para el eje: 1, 2, 2,5 o 5 × 10ⁿ por encima del valor.
function maximoEje(valor: number): number {
  if (valor <= 0) return 1;
  const base = 10 ** Math.floor(Math.log10(valor));
  return ([1, 2, 2.5, 5, 10].map((m) => m * base).find((m) => m >= valor)) ?? 10 * base;
}

function mensajeError(e: unknown): string {
  if (e instanceof ErrorApi && e.estado === 0) return t("No se pudo conectar con la API. Revisa que esté iniciada y recarga la página.");
  return e instanceof Error ? e.message : t("Ocurrió un error inesperado.");
}

function Leyenda() {
  return (
    <ul className="analisis__leyenda" aria-label={t("Alcances")}>
      {ORDEN.map((a) => (
        <li key={a}>
          <span className="leyenda__muestra" style={{ background: ALCANCES[a].color }} />
          {ALCANCES[a].nombre}
        </li>
      ))}
    </ul>
  );
}

// Detalle por alcance que se muestra al pasar el cursor o enfocar una barra.
function Detalle({ titulo, total, porAlcance }: { titulo: string; total: number; porAlcance: TotalesAlcance }) {
  return (
    <div className="analisis__detalle" role="tooltip">
      <strong>{titulo}</strong>
      <dl>
        {ORDEN.filter((a) => tDe(porAlcance, a) > 0).map((a) => (
          <div key={a}>
            <dt><span className="leyenda__muestra" style={{ background: ALCANCES[a].color }} />{ALCANCES[a].nombre}</dt>
            <dd>{formatoTonelada(tDe(porAlcance, a))} t</dd>
          </div>
        ))}
        <div className="analisis__detalle-total">
          <dt>{t("Total")}</dt>
          <dd>{formatoTonelada(total)} t</dd>
        </div>
      </dl>
    </div>
  );
}

function Tramos({ porAlcance, total }: { porAlcance: TotalesAlcance; total: number }) {
  return (
    <>
      {ORDEN.filter((a) => tDe(porAlcance, a) > 0).map((a) => (
        <span key={a} className="analisis__tramo"
          style={{ flexGrow: tDe(porAlcance, a) / (total || 1), background: ALCANCES[a].color }} />
      ))}
    </>
  );
}

function EvolucionMensual({ serie }: { serie: SerieMensual }) {
  const [activo, setActivo] = useState<string | null>(null);
  const maximo = maximoEje(Math.max(...serie.meses.map((m) => m.tCo2e)));
  const marcas = [maximo, maximo / 2, 0];

  return (
    <section className="tarjeta analisis__panel analisis__panel--ancho" aria-labelledby="titulo-mensual">
      <div className="analisis__cabecera">
        <div>
          <h2 id="titulo-mensual" className="seccion__titulo">{t("Evolución mensual")}</h2>
          <p className="analisis__nota">
            {t("tCO₂e por mes. Una factura que abarca dos meses se reparte según los días de cada uno.")}
          </p>
        </div>
        <Leyenda />
      </div>

      <div className="mensual" aria-hidden="true">
        <div className="mensual__eje">
          {marcas.map((m) => <span key={m}>{formatoTonelada(m).replace(/,?0+$/, "")}</span>)}
        </div>
        <div className="mensual__grafico">
          {marcas.map((m) => <span key={m} className="mensual__linea" style={{ bottom: `${(m / maximo) * 100}%` }} />)}
          {serie.meses.map((m) => (
            <div key={m.mes} className="mensual__columna"
              onMouseEnter={() => setActivo(m.mes)} onMouseLeave={() => setActivo(null)}>
              <div className="mensual__barra" style={{ height: `${(m.tCo2e / maximo) * 100}%` }}>
                <Tramos porAlcance={m.porAlcance} total={m.tCo2e} />
              </div>
              {activo === m.mes && (
                <Detalle titulo={nombreMesLargo.format(fechaMes(m.mes))} total={m.tCo2e} porAlcance={m.porAlcance} />
              )}
              <span className="mensual__mes">{nombreMes.format(fechaMes(m.mes)).replace(".", "")}</span>
            </div>
          ))}
        </div>
      </div>

      <details className="analisis__tabla">
        <summary>{t("Ver los datos en tabla")}</summary>
        <div className="tabla__envoltorio">
          <table className="tabla">
            <caption className="solo-lectores">{t("Emisiones por mes y alcance, en tCO₂e")}</caption>
            <thead>
              <tr>
                <th scope="col">{t("Mes")}</th>
                {ORDEN.map((a) => <th key={a} scope="col" className="tabla__num">{ALCANCES[a].nombre}</th>)}
                <th scope="col" className="tabla__num">{t("Total")}</th>
              </tr>
            </thead>
            <tbody>
              {serie.meses.map((m) => (
                <tr key={m.mes}>
                  <th scope="row">{nombreMesLargo.format(fechaMes(m.mes))}</th>
                  {ORDEN.map((a) => <td key={a} className="tabla__num">{formatoTonelada(tDe(m.porAlcance, a))}</td>)}
                  <td className="tabla__num"><strong>{formatoTonelada(m.tCo2e)}</strong></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </details>
    </section>
  );
}

// Barras horizontales: una fila por elemento, con la cifra y el porcentaje escritos al lado.
type Fila = { clave: string; nombre: string; detalle: string; tCo2e: number; porAlcance: TotalesAlcance };

function BarrasHorizontales({ id, titulo, nota, filas, total, vacio }: {
  id: string; titulo: string; nota: string; filas: Fila[]; total: number; vacio: string;
}) {
  const [activo, setActivo] = useState<string | null>(null);
  const mayor = Math.max(0, ...filas.map((f) => f.tCo2e));

  return (
    <section className="tarjeta analisis__panel" aria-labelledby={id}>
      <h2 id={id} className="seccion__titulo">{titulo}</h2>
      <p className="analisis__nota">{nota}</p>
      {filas.length === 0 ? (
        <p className="vacio">{vacio}</p>
      ) : (
        <ol className="barras">
          {filas.map((f) => (
            <li key={f.clave} className="barras__fila"
              onMouseEnter={() => setActivo(f.clave)} onMouseLeave={() => setActivo(null)}>
              <div className="barras__texto">
                <span className="barras__nombre">{f.nombre}</span>
                <span className="barras__cifra">
                  {formatoTonelada(f.tCo2e)} t
                  <small>{total > 0 ? formatoPorcentaje(f.tCo2e / total) : ""}</small>
                </span>
              </div>
              <div className="barras__pista" aria-hidden="true">
                <div className="barras__barra" style={{ width: `${mayor > 0 ? (f.tCo2e / mayor) * 100 : 0}%` }}>
                  <Tramos porAlcance={f.porAlcance} total={f.tCo2e} />
                </div>
              </div>
              <span className="barras__detalle">{f.detalle}</span>
              {activo === f.clave && <Detalle titulo={f.nombre} total={f.tCo2e} porAlcance={f.porAlcance} />}
            </li>
          ))}
        </ol>
      )}
    </section>
  );
}

const registros = (n: number) => tn(n, "1 registro", "{n} registros");

export default function Analisis() {
  const { usuario } = useSesion();
  const [periodos, setPeriodos] = useState<Periodo[]>([]);
  const [periodoId, setPeriodoId] = useState<number | null>(null);
  const [serie, setSerie] = useState<SerieMensual | null>(null);
  const [instalaciones, setInstalaciones] = useState<PanelInstalaciones | null>(null);
  const [categorias, setCategorias] = useState<PanelCategorias | null>(null);
  const [comparacion, setComparacion] = useState<ComparacionAnioBase | null>(null);
  const [configurando, setConfigurando] = useState(false);
  // Sube tras cambiar el año base o las metas: recarga la comparación.
  const [version, setVersion] = useState(0);
  const esAdmin = usuario?.rol === "admin";
  const [cargando, setCargando] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    api.periodos()
      .then((ps) => {
        setPeriodos(ps);
        setPeriodoId(ps[0]?.id ?? null);
        if (ps.length === 0) setCargando(false);
      })
      .catch((e) => {
        setError(mensajeError(e));
        setCargando(false);
      });
  }, []);

  useEffect(() => {
    if (periodoId === null) return;
    let cancelado = false;
    setCargando(true);
    Promise.all([api.serieMensual(periodoId), api.porInstalacion(periodoId), api.porCategoria(periodoId),
      api.vsAnioBase(periodoId)])
      .then(([s, i, c, b]) => {
        if (cancelado) return;
        setSerie(s);
        setInstalaciones(i);
        setCategorias(c);
        setComparacion(b);
        setError(null);
      })
      .catch((e) => { if (!cancelado) setError(mensajeError(e)); })
      .finally(() => { if (!cancelado) setCargando(false); });
    return () => { cancelado = true; };
  }, [periodoId, version]);

  const periodo = periodos.find((p) => p.id === periodoId) ?? null;
  const total = serie?.totalTCo2e ?? 0;

  return (
    <Marco>
      <div className="pagina">
        <header className="encabezado">
          <div>
            <p className="encabezado__antetitulo">{usuario?.organizacion.nombre}</p>
            <h1 className="cabecera__titulo">{periodo ? t("Análisis de emisiones {anio}", { anio: periodo.anio }) : t("Análisis de emisiones")}</h1>
            <p className="cabecera__texto">
              {t("Dónde y cuándo se emite, para decidir qué reducir primero. Solo cuentan los registros calculados.")}
            </p>
          </div>
          {periodos.length > 1 && (
            <div className="encabezado__acciones">
              <label className="campo campo--en-linea campo--periodo">
                <span>{t("Período")}</span>
                <select value={periodoId ?? ""} onChange={(e) => setPeriodoId(Number(e.target.value))}>
                  {periodos.map((p) => <option key={p.id} value={p.id}>{p.anio}</option>)}
                </select>
              </label>
            </div>
          )}
        </header>

        {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}

        {cargando && !error ? (
          <p className="vacio">{t("Cargando análisis…")}</p>
        ) : periodo === null ? (
          !error && <p className="vacio">{t("Todavía no hay períodos de reporte.")}</p>
        ) : serie && instalaciones && categorias && (
          total === 0 ? (
            <section className="tarjeta vacio-accion">
              <p className="vacio">
                {t("El período {anio} todavía no tiene emisiones calculadas.", { anio: periodo.anio })}{" "}
                {tj("{enlace} para registrar actividad y calcular.", { enlace: <a href="#/inventario">{t("Ve al inventario")}</a> })}
              </p>
              {esAdmin && (
                <button type="button" className="boton boton--chico boton--secundario" onClick={() => setConfigurando(true)}>
                  {t("Año base y metas")}
                </button>
              )}
            </section>
          ) : (
            <div className="analisis">
              <p className="analisis__total">
                {tj("Total del período: {total}", { total: <strong>{formatoTonelada(total)} tCO₂e</strong> })}
              </p>
              {comparacion && (
                <FrenteAnioBase comparacion={comparacion} esAdmin={esAdmin} onConfigurar={() => setConfigurando(true)} />
              )}
              <EvolucionMensual serie={serie} />
              <BarrasHorizontales
                id="titulo-instalaciones"
                titulo={t("Por instalación")}
                nota={t("De mayor a menor. Cada barra se divide por alcance.")}
                total={instalaciones.totalTCo2e}
                vacio={t("No hay instalaciones con emisiones calculadas.")}
                filas={instalaciones.instalaciones.map((i) => ({
                  clave: String(i.instalacionId),
                  nombre: i.nombre,
                  detalle: registros(i.registros),
                  tCo2e: i.tCo2e,
                  porAlcance: i.porAlcance,
                }))}
              />
              <BarrasHorizontales
                id="titulo-categorias"
                titulo={t("Por categoría")}
                nota={t("De mayor a menor. El color indica el alcance de la categoría.")}
                total={categorias.totalTCo2e}
                vacio={t("No hay categorías con emisiones calculadas.")}
                filas={categorias.categorias.map((c) => ({
                  clave: String(c.categoriaId),
                  nombre: c.nombre,
                  detalle: `${ALCANCES[c.alcance].nombre} · ${registros(c.registros)}`,
                  tCo2e: c.tCo2e,
                  porAlcance: [{ alcance: c.alcance, tCo2e: c.tCo2e }],
                }))}
              />
            </div>
          )
        )}
        {esAdmin && (
          <ConfigurarMetas abierto={configurando} periodos={periodos} onCerrar={() => setConfigurando(false)}
            onCambio={() => setVersion((v) => v + 1)} />
        )}
      </div>
    </Marco>
  );
}
