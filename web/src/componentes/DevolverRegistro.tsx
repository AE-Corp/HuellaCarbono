import { useState, type FormEvent } from "react";
import { api } from "../api";
import { ESTADOS_REGISTRO, formatoCantidad } from "../formato";
import type { Registro } from "../tipos";
import { Dialogo } from "./Dialogo";

type Props = {
  // Registro a devolver; null cierra el diálogo.
  registro: Registro | null;
  onCerrar: () => void;
  onDevuelto: (registro: Registro) => void;
};

// El revisor devuelve a borrador un registro revisado o aprobado, con un motivo obligatorio
// que queda en el historial para que quien lo cargó sepa qué corregir.
export function DevolverRegistro({ registro, onCerrar, onDevuelto }: Props) {
  const [motivo, setMotivo] = useState("");
  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const cerrar = () => {
    if (enviando) return;
    setMotivo("");
    setError(null);
    onCerrar();
  };

  async function enviar(e: FormEvent) {
    e.preventDefault();
    if (!registro) return;
    setEnviando(true);
    setError(null);
    try {
      await api.transicionRegistro(registro.id, "borrador", motivo.trim());
      setMotivo("");
      onDevuelto(registro);
    } catch (err) {
      setError(err instanceof Error ? err.message : "No se pudo rechazar el registro.");
    } finally {
      setEnviando(false);
    }
  }

  const nombre = registro ? (registro.referenciaDoc ?? `el registro ${registro.id}`) : "";

  return (
    <Dialogo abierto={registro !== null} onCerrar={cerrar} titulo="Rechazar registro">
      {registro && (
        <form className="formulario" onSubmit={enviar}>
          <p>
            <strong>{nombre}</strong> ({registro.categoria}, {formatoCantidad(registro.cantidad)} {registro.unidad}) pasa
            de {ESTADOS_REGISTRO[registro.estado].nombre.toLowerCase()} a borrador y se podrá corregir y editar de nuevo.
          </p>
          <label className="campo">
            <span>Motivo del rechazo</span>
            <textarea rows={3} value={motivo} onChange={(e) => setMotivo(e.target.value)} required maxLength={500}
              placeholder="Ej.: la cantidad no coincide con la factura" aria-describedby="ayuda-motivo-devolver" />
            <small id="ayuda-motivo-devolver" className="ayuda">
              Queda en el historial de cambios, junto con tu nombre y la fecha.
            </small>
          </label>
          {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
          <div className="formulario__acciones">
            <button className="boton boton--ancho" type="submit" disabled={enviando || motivo.trim().length === 0}>
              {enviando ? "Rechazando…" : "Rechazar"}
            </button>
            <button className="boton boton--secundario" type="button" onClick={cerrar} disabled={enviando}>
              Cancelar
            </button>
          </div>
        </form>
      )}
    </Dialogo>
  );
}
