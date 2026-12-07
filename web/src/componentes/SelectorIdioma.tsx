import { cambiarIdioma, leerPreferenciaIdioma, NOMBRE_IDIOMA, t, type PreferenciaIdioma } from "../i18n";

const OPCIONES: PreferenciaIdioma[] = ["sistema", "es", "en", "ko"];

// Idioma de la interfaz. Al elegir otro la página se recarga (la sesión se mantiene).
export function SelectorIdioma({ className }: { className?: string }) {
  return (
    <select className={className ? `idioma ${className}` : "idioma"} aria-label={t("Idioma")} title={t("Idioma")}
      defaultValue={leerPreferenciaIdioma()} onChange={(e) => cambiarIdioma(e.target.value as PreferenciaIdioma)}>
      {OPCIONES.map((o) => (
        <option key={o} value={o}>{o === "sistema" ? t("Idioma del navegador") : NOMBRE_IDIOMA[o]}</option>
      ))}
    </select>
  );
}
