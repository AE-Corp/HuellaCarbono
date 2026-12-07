import { useState } from "react";
import { api } from "../api";
import { formatoCantidad, formatoKg } from "../formato";
import type { Registro } from "../tipos";
import { Dialogo } from "./Dialogo";
import { t, tj } from "../i18n";

type Props = {
  // Registro a eliminar; null cierra el diálogo.
  registro: Registro | null;
  onCerrar: () => void;
  onEliminado: (registro: Registro, kgDescontados: number | null) => void;
};

// Confirmación antes de eliminar un registro: dice cuánto baja el total del período.
export function EliminarRegistro({ registro, onCerrar, onEliminado }: Props) {
  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const cerrar = () => {
    if (enviando) return;
    setError(null);
    onCerrar();
  };

  async function eliminar() {
    if (!registro) return;
    setEnviando(true);
    setError(null);
    try {
      const { kgDescontados } = await api.eliminarRegistro(registro.id);
      onEliminado(registro, kgDescontados);
    } catch (e) {
      setError(e instanceof Error ? e.message : t("No se pudo eliminar el registro."));
    } finally {
      setEnviando(false);
    }
  }

  const nombre = registro ? (registro.referenciaDoc ?? t("el registro {id}", { id: registro.id })) : "";

  return (
    <Dialogo abierto={registro !== null} onCerrar={cerrar} titulo={t("Eliminar registro")}>
      {registro && (
        <div className="formulario">
          <p>
            {tj("Se eliminará {nombre}: {categoria}, {cantidad} {unidad}.", {
              nombre: <strong>{nombre}</strong>, categoria: registro.categoria,
              cantidad: formatoCantidad(registro.cantidad), unidad: registro.unidad,
            })}
          </p>
          <p className={registro.kgCo2e !== null ? "mensaje mensaje--aviso" : "ayuda"}>
            {registro.kgCo2e !== null
              ? t("El total del período bajará {kg} kg CO₂e.", { kg: formatoKg(registro.kgCo2e) })
              : t("No estaba incluido en el total, que no cambiará.")}
          </p>
          <p className="ayuda">{t("No se puede deshacer. Quedará una copia del registro en el historial de cambios.")}</p>
          {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
          <div className="formulario__acciones">
            <button className="boton boton--ancho boton--peligro" type="button" onClick={eliminar} disabled={enviando}>
              {enviando ? t("Eliminando…") : t("Eliminar registro")}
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
