import { useState } from "react";

// Logo de la organización en el lateral. Sin logo cargado (o si la imagen no carga) se muestra la marca de Huella.
// Es decorativo: el nombre de la organización va escrito al lado.
export function LogoOrganizacion({ logo }: { logo: string | null }) {
  const [fallo, setFallo] = useState<string | null>(null);
  if (logo && fallo !== logo)
    return <img className="perfil__avatar perfil__avatar--logo" src={logo} alt="" onError={() => setFallo(logo)} />;
  return (
    <span className="perfil__avatar perfil__avatar--huella" aria-hidden="true">
      <span className="marca-grafica">
        <i style={{ flexGrow: 5, background: "var(--alcance-1)" }} />
        <i style={{ flexGrow: 3, background: "var(--alcance-2)" }} />
        <i style={{ flexGrow: 2, background: "var(--alcance-3)" }} />
      </span>
    </span>
  );
}
