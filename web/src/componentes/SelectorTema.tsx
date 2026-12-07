import { useState } from "react";
import { Icono, type NombreIcono } from "./Icono";
import { t } from "../i18n";

export type Tema = "claro" | "oscuro" | "sistema";

const CLAVE = "tema";
// Los botones solo muestran el icono; `nombre` es lo que leen los lectores de pantalla
// y lo que aparece al pasar el cursor.
const OPCIONES: { valor: Tema; icono: NombreIcono; nombre: string }[] = [
  { valor: "claro", icono: "sol", nombre: t("Tema claro") },
  { valor: "oscuro", icono: "luna", nombre: t("Tema oscuro") },
  { valor: "sistema", icono: "sistema", nombre: t("Tema del sistema") },
];

export function leerTema(): Tema {
  try {
    const t = localStorage.getItem(CLAVE);
    if (t === "claro" || t === "oscuro") return t;
  } catch {
    // Sin acceso al almacenamiento (navegación privada, bloqueo de cookies): se usa el del sistema.
  }
  return "sistema";
}

// data-theme en <html> fija el tema; sin él, los estilos siguen la preferencia del sistema.
// index.html aplica lo mismo antes de cargar React, para que la página no parpadee al abrir.
export function aplicarTema(tema: Tema) {
  const raiz = document.documentElement;
  if (tema === "sistema") delete raiz.dataset.theme;
  else raiz.dataset.theme = tema === "oscuro" ? "dark" : "light";
}

export function SelectorTema({ className }: { className?: string }) {
  const [tema, setTema] = useState<Tema>(leerTema);

  function elegir(t: Tema) {
    setTema(t);
    aplicarTema(t);
    try {
      if (t === "sistema") localStorage.removeItem(CLAVE);
      else localStorage.setItem(CLAVE, t);
    } catch {
      // Se aplica igual, solo que no se recordará en la próxima visita.
    }
  }

  return (
    <div className={className ? `tema ${className}` : "tema"} role="group" aria-label={t("Tema de colores")}>
      {OPCIONES.map((o) => (
        <button key={o.valor} type="button" className="tema__opcion" aria-pressed={tema === o.valor}
          aria-label={o.nombre} title={o.nombre} onClick={() => elegir(o.valor)}>
          <Icono nombre={o.icono} />
        </button>
      ))}
    </div>
  );
}
