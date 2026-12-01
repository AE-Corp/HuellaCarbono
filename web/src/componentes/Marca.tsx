import "../inicio.css";

// Con sesión, la marca lleva al inventario (la página informativa es solo para visitantes).
export function Marca({ href = "#/" }: { href?: string }) {
  return (
    <a className="inicio__marca" href={href}>
      <span className="marca-grafica" aria-hidden="true">
        <i style={{ flexGrow: 5, background: "var(--alcance-1)" }} />
        <i style={{ flexGrow: 3, background: "var(--alcance-2)" }} />
        <i style={{ flexGrow: 2, background: "var(--alcance-3)" }} />
      </span>
      Inventario de emisiones
    </a>
  );
}
