import { useEffect, useId, useRef, type ReactNode } from "react";
import { Icono } from "./Icono";
import { t } from "../i18n";

type Props = {
  abierto: boolean;
  onCerrar: () => void;
  titulo: string;
  descripcion?: string;
  // "lateral": panel que entra desde la derecha (formularios largos); "centro": diálogo chico.
  variante?: "lateral" | "centro";
  children: ReactNode;
};

// Usa <dialog> nativo con showModal(): el navegador atrapa el foco, cierra con Escape y
// devuelve el foco al elemento que lo abrió.
export function Dialogo({ abierto, onCerrar, titulo, descripcion, variante = "centro", children }: Props) {
  const ref = useRef<HTMLDialogElement>(null);
  const idTitulo = useId();
  const idDescripcion = useId();

  useEffect(() => {
    const d = ref.current;
    if (!d) return;
    if (abierto && !d.open) d.showModal();
    else if (!abierto && d.open) d.close();
  }, [abierto]);

  return (
    <dialog
      ref={ref}
      className={`dialogo dialogo--${variante}`}
      aria-labelledby={idTitulo}
      aria-describedby={descripcion ? idDescripcion : undefined}
      onClose={onCerrar}
      // Un clic en el fondo oscurecido llega al propio <dialog>: se cierra.
      onClick={(e) => { if (e.target === ref.current) onCerrar(); }}
    >
      {abierto && (
        <div className="dialogo__caja">
          <header className="dialogo__cabecera">
            <div>
              <h2 id={idTitulo} className="dialogo__titulo">{titulo}</h2>
              {descripcion && <p id={idDescripcion} className="dialogo__descripcion">{descripcion}</p>}
            </div>
            <button type="button" className="boton-icono" onClick={onCerrar} aria-label={t("Cerrar")}>
              <Icono nombre="cerrar" />
            </button>
          </header>
          <div className="dialogo__cuerpo">{children}</div>
        </div>
      )}
    </dialog>
  );
}
