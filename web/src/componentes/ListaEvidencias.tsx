import { useState } from "react";
import { api } from "../api";
import { guardarArchivo } from "../archivos";
import { formatoFechaHoraCorta } from "../formato";
import type { Evidencia } from "../tipos";
import { LOCALE, t } from "../i18n";

const TIPOS: Record<string, string> = {
  "application/pdf": "PDF",
  "application/xml": "XML",
  "image/png": "PNG",
  "image/jpeg": "JPG",
  "image/webp": "WEBP",
};

const unDecimal = new Intl.NumberFormat(LOCALE, { maximumFractionDigits: 1 });

export function formatoTamano(bytes: number | null): string {
  if (bytes === null) return "";
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${unDecimal.format(bytes / 1024)} KB`;
  return `${unDecimal.format(bytes / 1024 / 1024)} MB`;
}

type Props = {
  evidencias: Evidencia[];
  // Si se indica, cada evidencia muestra «Eliminar».
  onEliminar?: (evidencia: Evidencia) => void;
  ocupado?: boolean;
  onError: (mensaje: string) => void;
};

// Lista de archivos de respaldo con su descarga. La huella SHA-256 permite comprobar que el archivo
// descargado es el mismo que se adjuntó.
export function ListaEvidencias({ evidencias, onEliminar, ocupado = false, onError }: Props) {
  const [descargando, setDescargando] = useState<number | null>(null);

  async function descargar(e: Evidencia) {
    setDescargando(e.id);
    try {
      const { archivo, nombre } = await api.descargarEvidencia(e.id, e.nombre);
      guardarArchivo(archivo, nombre);
    } catch (err) {
      onError(err instanceof Error ? err.message : t("No se pudo descargar el archivo."));
    } finally {
      setDescargando(null);
    }
  }

  return (
    <ul className="evidencias">
      {evidencias.map((e) => (
        <li key={e.id} className="evidencia">
          <span className="evidencia__tipo" aria-hidden="true">{TIPOS[e.tipoContenido ?? ""] ?? "—"}</span>
          <div className="evidencia__datos">
            <span className="evidencia__nombre">{e.nombre}</span>
            <span className="evidencia__meta">
              {formatoTamano(e.tamano)} · {formatoFechaHoraCorta(e.subidoEn)}{e.subidoPor ? ` · ${e.subidoPor}` : ""}
            </span>
            <span className="evidencia__hash" title={`SHA-256: ${e.hashSha256}`}>
              SHA-256 {e.hashSha256.slice(0, 12)}…
            </span>
          </div>
          <div className="evidencia__acciones">
            <button type="button" className="boton boton--chico boton--secundario"
              onClick={() => descargar(e)} disabled={descargando === e.id}
              aria-label={t("Descargar {nombre}", { nombre: e.nombre })}>
              {descargando === e.id ? t("Descargando…") : t("Descargar")}
            </button>
            {onEliminar && (
              <button type="button" className="boton boton--chico boton--secundario boton--peligro-suave"
                onClick={() => onEliminar(e)} disabled={ocupado} aria-label={t("Eliminar {nombre}", { nombre: e.nombre })}>
                {t("Eliminar")}
              </button>
            )}
          </div>
        </li>
      ))}
    </ul>
  );
}
