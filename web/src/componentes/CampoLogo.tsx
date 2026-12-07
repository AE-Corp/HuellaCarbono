import { useId, useState, type ChangeEvent } from "react";
import { Icono } from "./Icono";
import { t } from "../i18n";

// Imagen elegida y todavía sin guardar: `vista` es la data URL para la vista previa y `base64` lo que va a la API.
export type LogoElegido = { base64: string; vista: string };
// undefined = sin cambios · null = quitar el logo actual · LogoElegido = reemplazarlo
export type CambioLogo = LogoElegido | null | undefined;

const TIPOS = ["image/png", "image/jpeg", "image/webp"];
const MAXIMO = 512 * 1024; // el mismo tope que la API

function leer(archivo: File): Promise<LogoElegido> {
  return new Promise((resolver, rechazar) => {
    const lector = new FileReader();
    lector.onload = () => {
      const vista = String(lector.result);
      resolver({ vista, base64: vista.slice(vista.indexOf(",") + 1) });
    };
    lector.onerror = () => rechazar(new Error(t("No se pudo leer la imagen.")));
    lector.readAsDataURL(archivo);
  });
}

type Props = {
  actual?: string | null; // URL del logo guardado
  valor: CambioLogo;
  onCambio: (valor: CambioLogo) => void;
  deshabilitado?: boolean;
};

export function CampoLogo({ actual = null, valor, onCambio, deshabilitado = false }: Props) {
  const id = useId();
  const [error, setError] = useState<string | null>(null);
  const vista = valor ? valor.vista : valor === null ? null : actual;

  async function elegir(e: ChangeEvent<HTMLInputElement>) {
    const archivo = e.target.files?.[0];
    e.target.value = ""; // permite volver a elegir el mismo archivo
    if (!archivo) return;
    setError(null);
    if (!TIPOS.includes(archivo.type)) return setError(t("El logo debe ser una imagen PNG, JPG o WebP."));
    if (archivo.size > MAXIMO) return setError(t("La imagen no puede superar los 512 KB."));
    try {
      onCambio(await leer(archivo));
    } catch (err) {
      setError(err instanceof Error ? err.message : t("No se pudo leer la imagen."));
    }
  }

  return (
    <div className="campo">
      <span id={`${id}-titulo`}>{t("Logo de la organización")} <span className="logo-campo__opcional">{t("(opcional)")}</span></span>
      <div className="logo-campo">
        <div className="logo-campo__vista">
          {vista ? <img src={vista} alt={t("Vista previa del logo")} /> : <Icono nombre="imagen" />}
        </div>
        <div className="logo-campo__acciones">
          <label className={`boton boton--secundario boton--chico${deshabilitado ? " boton--inactivo" : ""}`}>
            {vista ? t("Cambiar imagen") : t("Elegir imagen")}
            <input type="file" className="solo-lectores" accept={TIPOS.join(",")} onChange={elegir}
              disabled={deshabilitado} aria-describedby={`${id}-ayuda`} />
          </label>
          {vista && (
            <button type="button" className="boton boton--secundario boton--chico" disabled={deshabilitado}
              onClick={() => { setError(null); onCambio(actual ? null : undefined); }}>
              {t("Quitar")}
            </button>
          )}
        </div>
      </div>
      <small className="ayuda" id={`${id}-ayuda`}>{t("PNG, JPG o WebP de hasta 512 KB. Se ve mejor si es cuadrado.")}</small>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
    </div>
  );
}
