import type { CSSProperties } from "react";
import { ALCANCES, formatoPorcentaje, formatoTonelada } from "../formato";
import type { CodigoAlcance } from "../tipos";
import { Icono, type NombreIcono } from "./Icono";
import { Marca } from "./Marca";
import { SelectorIdioma } from "./SelectorIdioma";
import { SelectorTema } from "./SelectorTema";
import "../inicio.css";
import { t } from "../i18n";

// Página informativa para visitantes. Con sesión iniciada no se muestra: App redirige al inventario.

const NODOS_RUTA = [
  { titulo: t("Registro de actividad"), valor: t("1.000 l de diésel"), detalle: t("Factura FAC-001, enero de 2025") },
  { titulo: t("Factor de emisión vigente"), valor: t("2,68 kg CO₂e por litro"), detalle: t("El cálculo guarda qué factor se usó") },
  { titulo: t("Emisión calculada"), valor: t("2.680 kg CO₂e"), detalle: t("Alcance 1, combustión móvil") },
];

const PASOS = [
  {
    titulo: t("Registra la actividad"),
    texto: t("Ingresa litros, kWh, gastos u otras cantidades junto a su factura. El motor convierte galones a litros, MWh a kWh y otras equivalencias."),
  },
  {
    titulo: t("Calcula el período"),
    texto: t("Para cada registro se elige el factor vigente en su fecha, con preferencia por el de la región de la instalación. Los registros sin factor aplicable quedan señalados."),
  },
  {
    titulo: t("Revisa el total por alcance"),
    texto: t("Mira el total y su reparto entre Alcance 1, 2 y 3. Si corriges un dato, vuelves a calcular y el cálculo anterior se conserva como historial."),
  },
];

const TEXTO_ALCANCE: Record<CodigoAlcance, string> = {
  "1": t("Combustibles de la flota propia, calderas y procesos de la empresa."),
  "2": t("Electricidad adquirida a la red. Hoy se calcula con el método basado en ubicación."),
  "3": t("Compras, transporte y otras fuentes indirectas. Hoy se estima por gasto."),
};

const FUNCIONES: { icono: NombreIcono; titulo: string; texto: string }[] = [
  { icono: "traza", titulo: t("Trazabilidad completa"), texto: t("Cada emisión guarda su registro, su documento y el factor exacto con que se calculó.") },
  { icono: "ubicacion", titulo: t("Factores por región y fecha"), texto: t("Se aplica el factor vigente en la fecha del registro y el de la región de cada instalación.") },
  { icono: "usuarios", titulo: t("Roles para tu equipo"), texto: t("Administradores, analistas, revisores y auditores, cada uno con sus permisos.") },
  { icono: "historial", titulo: t("Historial de cambios"), texto: t("Quién cambió qué y cuándo, con el valor anterior y el nuevo, listo para una auditoría.") },
  { icono: "descarga", titulo: t("Descarga en Excel y PDF"), texto: t("Exporta el inventario del período para reportes y revisiones externas.") },
];

// Cifras de la vista previa: solo ilustrativas.
const EJEMPLO: { alcance: CodigoAlcance; t: number }[] = [
  { alcance: "1", t: 18.216 },
  { alcance: "2", t: 15.104 },
  { alcance: "3", t: 9.496 },
];
const TOTAL_EJEMPLO = EJEMPLO.reduce((s, p) => s + p.t, 0);

function irA(id: string) {
  const destino = document.getElementById(id);
  if (!destino) return;
  const reducido = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  destino.scrollIntoView({ behavior: reducido ? "auto" : "smooth", block: "start" });
  destino.focus({ preventScroll: true });
}

function VistaPrevia() {
  return (
    <figure className="vista">
      <div className="vista__marco tarjeta" aria-hidden="true">
        <p className="vista__antetitulo">{t("Inventario de emisiones {anio}", { anio: 2025 })}</p>
        <p className="vista__total">
          {formatoTonelada(TOTAL_EJEMPLO)} <span>tCO₂e</span>
        </p>
        <div className="banda vista__banda">
          {EJEMPLO.map((p) => (
            <div key={p.alcance} className="banda__tramo" style={{ flexGrow: p.t, background: ALCANCES[p.alcance].color }} />
          ))}
        </div>
        <ul className="vista__leyenda">
          {EJEMPLO.map((p) => (
            <li key={p.alcance}>
              <span className="leyenda__muestra" style={{ background: ALCANCES[p.alcance].color }} />
              <span>{ALCANCES[p.alcance].nombre}</span>
              <strong>{formatoPorcentaje(p.t / TOTAL_EJEMPLO)}</strong>
            </li>
          ))}
        </ul>
      </div>
      <figcaption className="vista__nota">
        {t("Vista de ejemplo del panel: {total} tCO₂e repartidas entre los tres alcances.", { total: formatoTonelada(TOTAL_EJEMPLO) })}
      </figcaption>
    </figure>
  );
}

function Acciones() {
  return (
    <div className="inicio__acciones">
      <a className="boton" href="#/registro">
        {t("Crear cuenta")}
        <Icono nombre="flecha" />
      </a>
      <a className="boton boton--secundario" href="#/ingresar">{t("Ingresar")}</a>
    </div>
  );
}

export function Inicio() {
  return (
    <div className="inicio">
      <header className="portal">
        <div className="portal__contenido">
          <Marca />
          <nav className="portal__nav" aria-label={t("Secciones de la página")}>
            <button type="button" onClick={() => irA("como-funciona")}>{t("Cómo funciona")}</button>
            <button type="button" onClick={() => irA("alcances")}>{t("Alcances")}</button>
            <button type="button" onClick={() => irA("incluye")}>{t("Qué incluye")}</button>
          </nav>
          <div className="portal__acciones">
            <SelectorTema className="tema--compacto" />
            <SelectorIdioma />
            <a className="portal__ingresar" href="#/ingresar">{t("Ingresar")}</a>
            <a className="boton boton--chico" href="#/registro">{t("Crear cuenta")}</a>
          </div>
        </div>
      </header>

      <main className="pagina">
        <section className="inicio__portada" aria-labelledby="titulo-portada">
          <div>
            <p className="inicio__antetitulo">{t("Huella de carbono por alcance para organizaciones")}</p>
            <h1 id="titulo-portada" className="inicio__titulo">
              {t("Cada tonelada de CO₂e, con su registro y su factor")}
            </h1>
            <p className="inicio__texto">
              {t("Calcula el inventario de emisiones de tu organización. Cada cifra se puede seguir hasta su factura y hasta el factor de emisión que se usó.")}
            </p>
            <Acciones />
          </div>
          <VistaPrevia />
        </section>

        <section className="inicio__seccion" aria-labelledby="titulo-ruta">
          <h2 id="titulo-ruta" className="seccion__titulo">{t("La ruta de una cifra")}</h2>
          <ol className="ruta">
            {NODOS_RUTA.map((n, i) => (
              <li key={n.titulo} className={i === NODOS_RUTA.length - 1 ? "ruta__nodo ruta__nodo--final" : "ruta__nodo"}
                style={{ "--orden": i } as CSSProperties}>
                <h3 className="ruta__titulo">{n.titulo}</h3>
                <p className="ruta__valor">{n.valor}</p>
                <p className="ruta__detalle">{n.detalle}</p>
              </li>
            ))}
          </ol>
        </section>

        <section id="como-funciona" tabIndex={-1} className="inicio__seccion" aria-labelledby="titulo-pasos">
          <h2 id="titulo-pasos" className="seccion__titulo">{t("Cómo funciona")}</h2>
          <ol className="pasos">
            {PASOS.map((p) => (
              <li key={p.titulo} className="pasos__item">
                <h3 className="pasos__titulo">{p.titulo}</h3>
                <p>{p.texto}</p>
              </li>
            ))}
          </ol>
        </section>

        <section id="alcances" tabIndex={-1} className="inicio__seccion" aria-labelledby="titulo-alcances">
          <h2 id="titulo-alcances" className="seccion__titulo">{t("Qué cubre cada alcance")}</h2>
          <ul className="alcances">
            {(["1", "2", "3"] as CodigoAlcance[]).map((a) => (
              <li key={a} className="alcances__item" style={{ borderTopColor: ALCANCES[a].color }}>
                <h3 className="alcances__titulo">{ALCANCES[a].nombre}</h3>
                <p className="alcances__subtitulo">{ALCANCES[a].detalle}</p>
                <p>{TEXTO_ALCANCE[a]}</p>
              </li>
            ))}
          </ul>
        </section>

        <section id="incluye" tabIndex={-1} className="inicio__seccion incluye" aria-labelledby="titulo-incluye">
          <div>
            <h2 id="titulo-incluye" className="seccion__titulo">{t("Qué incluye")}</h2>
            <p className="incluye__texto">{t("Pensado para que el inventario resista una revisión: nada se calcula sin dejar rastro.")}</p>
          </div>
          <ul className="incluye__lista">
            {FUNCIONES.map((f) => (
              <li key={f.titulo} className="incluye__item">
                <span className="incluye__icono"><Icono nombre={f.icono} /></span>
                <div>
                  <h3 className="incluye__titulo">{f.titulo}</h3>
                  <p>{f.texto}</p>
                </div>
              </li>
            ))}
          </ul>
        </section>

        <section className="cierre tarjeta" aria-labelledby="titulo-cierre">
          <div>
            <h2 id="titulo-cierre" className="seccion__titulo">{t("Empieza tu primer inventario")}</h2>
            <p>{t("Crea la cuenta de tu organización, agrega tus instalaciones y registra la actividad del año.")}</p>
          </div>
          <Acciones />
        </section>
      </main>

      <footer className="pagina inicio__pie">
        {t("Los factores de emisión incluidos son de ejemplo. Reemplázalos por una fuente oficial (DEFRA, IPCC o el factor de la red eléctrica de tu país) antes de reportar emisiones reales.")}
      </footer>
    </div>
  );
}
