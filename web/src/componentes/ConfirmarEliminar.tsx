import { useState, type ReactNode } from "react";
import { Dialogo } from "./Dialogo";
import { t } from "../i18n";

type Props = {
  abierto: boolean;
  titulo: string;
  // Qué se elimina y qué consecuencias tiene.
  children: ReactNode;
  textoBoton: string;
  // Hace la eliminación; si falla (p. ej. 409), el mensaje de la API se muestra en el diálogo.
  eliminar: () => Promise<void>;
  onCerrar: () => void;
};

// Confirmación antes de eliminar algo que no se puede deshacer.
export function ConfirmarEliminar({ abierto, titulo, children, textoBoton, eliminar, onCerrar }: Props) {
  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const cerrar = () => {
    if (enviando) return;
    setError(null);
    onCerrar();
  };

  async function confirmar() {
    setEnviando(true);
    setError(null);
    try {
      await eliminar();
    } catch (e) {
      setError(e instanceof Error ? e.message : t("No se pudo eliminar."));
    } finally {
      setEnviando(false);
    }
  }

  return (
    <Dialogo abierto={abierto} onCerrar={cerrar} titulo={titulo}>
      {abierto && (
        <div className="formulario">
          {children}
          <p className="ayuda">{t("No se puede deshacer. Quedará una copia en el historial de cambios.")}</p>
          {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
          <div className="formulario__acciones">
            <button className="boton boton--ancho boton--peligro" type="button" onClick={confirmar} disabled={enviando}>
              {enviando ? t("Eliminando…") : textoBoton}
            </button>
            <button className="boton boton--secundario" type="button" onClick={cerrar} disabled={enviando}>
              {t("Cancelar")}
            </button>
          </div>
        </div>
      )}
    </Dialogo>
  );
}
