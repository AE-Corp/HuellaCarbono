import "../inicio.css";

export function Marca() {
  return (
    <a className="inicio__marca" href="#/">
      <span className="marca-grafica" aria-hidden="true">
        <i style={{ flexGrow: 5, background: "var(--alcance-1)" }} />
        <i style={{ flexGrow: 3, background: "var(--alcance-2)" }} />
        <i style={{ flexGrow: 2, background: "var(--alcance-3)" }} />
      </span>
      Inventario de emisiones
    </a>
  );
}
