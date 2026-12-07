import { useEffect, useRef, useState, type ChangeEvent } from "react";
import { api } from "../api";
import { base64 } from "../archivos";
import type { Evidencia, Registro } from "../tipos";
import { ConfirmarEliminar } from "./ConfirmarEliminar";
import { Dialogo } from "./Dialogo";
import { formatoTamano, ListaEvidencias } from "./ListaEvidencias";
import { t, tj, tn } from "../i18n";

const TAMANO_MAXIMO = 10 * 1024 * 1024;
const ACEPTA = ".pdf,.png,.jpg,.jpeg,.webp,.xml,application/pdf,image/png,image/jpeg,image/webp,application/xml,text/xml";

type Props = {
  // Registro cuyas evidencias se ven; null cierra el diálogo.
  registro: Registro | null;
  // Admin y analista con el período abierto.
  puedeAdjuntar: boolean;
  onCerrar: () => void;
  // Tras adjuntar o eliminar: la tabla actualiza el número de evidencias.
  onCambio: () => void;
};

// Respaldo de un registro: lista con descarga para todos; adjuntar y eliminar para quien puede editar.
// Un registro aprobado acepta respaldo nuevo, pero no pierde el que tiene (la API lo exige).
export function EvidenciasRegistro({ registro, puedeAdjuntar, onCerrar, onCambio }: Props) {
  const [evidencias, setEvidencias] = useState<Evidencia[] | null>(null);
  const [subiendo, setSubiendo] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);
  const [porEliminar, setPorEliminar] = useState<Evidencia | null>(null);
  const entrada = useRef<HTMLInputElement>(null);

  useEffect(() => {
    if (!registro) return;
    let vigente = true;
    setEvidencias(null);
    setError(null);
    setAviso(null);
    api.evidencias(registro.id)
      .then((e) => { if (vigente) setEvidencias(e); })
      .catch((e) => { if (vigente) setError(e instanceof Error ? e.message : t("No se pudieron cargar las evidencias.")); });
    return () => { vigente = false; };
  }, [registro]);

  const puedeEliminar = puedeAdjuntar && (registro?.estado === "borrador" || registro?.estado === "revisado");

  // Se pueden elegir varios archivos: se suben de a uno y se informa cuáles no se pudieron adjuntar.
  async function adjuntar(e: ChangeEvent<HTMLInputElement>) {
    const archivos = Array.from(e.target.files ?? []);
    e.target.value = "";
    if (!registro || archivos.length === 0) return;
    setError(null);
    setAviso(null);
    const fallas: string[] = [];
    let adjuntados = 0;
    for (const archivo of archivos) {
      if (archivo.size > TAMANO_MAXIMO) {
        fallas.push(t("{archivo}: supera los 10 MB.", { archivo: archivo.name }));
        continue;
      }
      setSubiendo(archivo.name);
      try {
        const nueva = await api.adjuntarEvidencia(registro.id, archivo.name, base64(await archivo.arrayBuffer()));
        setEvidencias((lista) => [...(lista ?? []), nueva]);
        adjuntados++;
      } catch (err) {
        fallas.push(`${archivo.name}: ${err instanceof Error ? err.message : t("no se pudo adjuntar.")}`);
      }
    }
    setSubiendo(null);
    if (adjuntados > 0) {
      setAviso(tn(adjuntados, "1 archivo adjuntado.", "{n} archivos adjuntados."));
      onCambio();
    }
    if (fallas.length > 0) setError(fallas.join(" "));
  }

  const nombre = registro ? (registro.referenciaDoc ?? t("Registro {id}", { id: registro.id })) : "";

  return (
    <>
      <Dialogo abierto={registro !== null} onCerrar={onCerrar} titulo={t("Evidencias")}
        descripcion={registro ? `${nombre} · ${registro.categoria}` : undefined}>
        <div className="evidencias-registro">
          {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
          {aviso && <p className="mensaje mensaje--ok" role="status">{aviso}</p>}

          {evidencias === null ? (
            !error && <p className="vacio">{t("Cargando…")}</p>
          ) : evidencias.length === 0 ? (
            <p className="vacio">
              {t("Este registro no tiene respaldo adjunto.")}
              {puedeAdjuntar ? " " + t("Adjunta la factura, la boleta o una foto del medidor.") : ""}
            </p>
          ) : (
            <ListaEvidencias evidencias={evidencias} onError={setError} ocupado={subiendo !== null}
              onEliminar={puedeEliminar ? setPorEliminar : undefined} />
          )}

          {puedeAdjuntar && (
            <div className="evidencias-registro__adjuntar">
              <input ref={entrada} type="file" accept={ACEPTA} multiple onChange={adjuntar} hidden />
              <button type="button" className="boton" onClick={() => entrada.current?.click()} disabled={subiendo !== null}>
                {subiendo ? t("Adjuntando {archivo}…", { archivo: subiendo }) : t("Adjuntar archivos")}
              </button>
              <p className="ayuda">{t("PDF, PNG, JPG, WEBP o XML (DTE), hasta {tamano} cada uno.", { tamano: formatoTamano(TAMANO_MAXIMO) })}</p>
            </div>
          )}
          {puedeAdjuntar && !puedeEliminar && evidencias !== null && evidencias.length > 0 && (
            <p className="ayuda">{t("El registro está aprobado: puedes agregar respaldo, pero no eliminar el que tiene.")}</p>
          )}
        </div>
      </Dialogo>

      <ConfirmarEliminar
        abierto={porEliminar !== null}
        titulo={t("Eliminar evidencia")}
        textoBoton={t("Eliminar evidencia")}
        onCerrar={() => setPorEliminar(null)}
        eliminar={async () => {
          if (!porEliminar) return;
          await api.eliminarEvidencia(porEliminar.id);
          setEvidencias((lista) => (lista ?? []).filter((x) => x.id !== porEliminar.id));
          setAviso(t("{archivo} eliminado. Queda constancia en el historial.", { archivo: porEliminar.nombre }));
          setPorEliminar(null);
          onCambio();
        }}
      >
        <p>
          {tj("Se eliminará {archivo} del respaldo de {nombre}. El historial conserva su nombre y su huella SHA-256, pero no el archivo.", {
            archivo: <strong>{porEliminar?.nombre}</strong>, nombre,
          })}
        </p>
      </ConfirmarEliminar>
    </>
  );
}
