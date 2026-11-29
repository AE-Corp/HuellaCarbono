import type { CSSProperties } from "react";
import { useSesion } from "../sesion";
import { Marca } from "./Marca";
import "../inicio.css";

const NODOS_RUTA = [
  {
    titulo: "Registro de actividad",
    valor: "1.000 l de diésel",
    detalle: "Factura FAC-001, enero de 2025",
  },
  {
    titulo: "Factor de emisión vigente",
    valor: "2,68 kg CO₂e por litro",
    detalle: "El cálculo guarda qué factor se usó",
  },
  {
    titulo: "Emisión calculada",
    valor: "2.680 kg CO₂e",
    detalle: "Alcance 1, combustión móvil",
  },
];

const PASOS = [
  {
    titulo: "Registra la actividad",
    texto:
      "Ingresa litros, kWh, gastos u otras cantidades junto a su factura. Las unidades pueden variar: el motor convierte galones a litros, MWh a kWh y otras equivalencias.",
  },
  {
    titulo: "Calcula el período",
    texto:
      "Para cada registro se elige el factor vigente en su fecha, con preferencia por el de la región de la instalación. Los registros sin factor aplicable quedan señalados.",
  },
  {
    titulo: "Revisa el total por alcance",
    texto:
      "Mira el total y su reparto entre Alcance 1, 2 y 3. Si corriges un dato, vuelves a calcular y el cálculo anterior se conserva como historial.",
  },
];

const ALCANCES = [
  {
    nombre: "Alcance 1",
    color: "var(--alcance-1)",
    texto: "Emisiones directas: combustibles de la flota propia, calderas y procesos de la empresa.",
  },
  {
    nombre: "Alcance 2",
    color: "var(--alcance-2)",
    texto: "Electricidad adquirida a la red. Hoy se calcula con el método basado en ubicación.",
  },
  {
    nombre: "Alcance 3",
    color: "var(--alcance-3)",
    texto: "Cadena de valor: compras, transporte y otras fuentes indirectas. Hoy se estima por gasto.",
  },
];

export function Inicio() {
  const { usuario } = useSesion();
  const acciones = usuario ? (
    <a className="boton boton--enlace" href="#/inventario">Abrir inventario</a>
  ) : (
    <>
      <a className="boton boton--enlace" href="#/registro">Crear cuenta</a>
      <a className="boton boton--secundario boton--enlace" href="#/ingresar">Ingresar</a>
    </>
  );

  return (
    <div className="pagina inicio">
      <header className="inicio__cabecera">
        <Marca />
        <div className="inicio__acciones">{acciones}</div>
      </header>

      <main>
        <section className="inicio__portada" aria-labelledby="titulo-portada">
          <h1 id="titulo-portada" className="inicio__titulo">
            Cada tonelada de CO₂e, con su registro y su factor
          </h1>
          <p className="inicio__texto">
            Calcula la huella de carbono de tu organización por alcance. Cada cifra del inventario
            se puede seguir hasta su factura y hasta el factor de emisión que se usó.
          </p>
          <div className="inicio__acciones">{acciones}</div>
        </section>

        <section className="inicio__seccion" aria-labelledby="titulo-ruta">
          <h2 id="titulo-ruta" className="seccion__titulo">La ruta de una cifra</h2>
          <ol className="ruta">
            {NODOS_RUTA.map((n, i) => (
              <li
                key={n.titulo}
                className={i === NODOS_RUTA.length - 1 ? "ruta__nodo ruta__nodo--final" : "ruta__nodo"}
                style={{ "--orden": i } as CSSProperties}
              >
                <h3 className="ruta__titulo">{n.titulo}</h3>
                <p className="ruta__valor">{n.valor}</p>
                <p className="ruta__detalle">{n.detalle}</p>
              </li>
            ))}
          </ol>
          <p className="inicio__nota">Ejemplo con los datos de demostración incluidos.</p>
        </section>

        <section className="inicio__seccion" aria-labelledby="titulo-pasos">
          <h2 id="titulo-pasos" className="seccion__titulo">Cómo funciona</h2>
          <ol className="pasos">
            {PASOS.map((p) => (
              <li key={p.titulo} className="pasos__item">
                <h3 className="pasos__titulo">{p.titulo}</h3>
                <p>{p.texto}</p>
              </li>
            ))}
          </ol>
        </section>

        <section className="inicio__seccion" aria-labelledby="titulo-alcances">
          <h2 id="titulo-alcances" className="seccion__titulo">Qué cubre cada alcance</h2>
          <ul className="alcances">
            {ALCANCES.map((a) => (
              <li key={a.nombre} className="alcances__item" style={{ borderTopColor: a.color }}>
                <h3 className="alcances__titulo">{a.nombre}</h3>
                <p>{a.texto}</p>
              </li>
            ))}
          </ul>
        </section>
      </main>

      <footer className="inicio__pie">
        Los factores de emisión incluidos son de ejemplo. Reemplázalos por una fuente oficial (DEFRA,
        IPCC o el factor de la red eléctrica de tu país) antes de reportar emisiones reales.
      </footer>
    </div>
  );
}
