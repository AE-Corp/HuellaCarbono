import { useState, type FormEvent } from "react";
import { api } from "../api";
import { useSesion } from "../sesion";
import { CampoLogo, type CambioLogo } from "./CampoLogo";
import { t } from "../i18n";

// Nombre y logo de la organización, en «Mi cuenta». Solo se muestra a administradores (la API también lo exige).
export function FormOrganizacion() {
  const { usuario, actualizar } = useSesion();
  const [nombre, setNombre] = useState(usuario?.organizacion.nombre ?? "");
  const [logo, setLogo] = useState<CambioLogo>(undefined);
  const [error, setError] = useState<string | null>(null);
  const [exito, setExito] = useState(false);
  const [enviando, setEnviando] = useState(false);

  if (!usuario) return null;
  const org = usuario.organizacion;
  const nombreCambio = nombre.trim() !== org.nombre;
  const hayCambios = nombreCambio || logo !== undefined;

  async function guardar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setExito(false);
    setEnviando(true);
    try {
      if (nombreCambio) await api.editarOrganizacion(nombre);
      if (logo === null) await api.quitarLogo();
      else if (logo) await api.subirLogo(logo.base64);
      setLogo(undefined);
      setExito(true);
    } catch (err) {
      setError(err instanceof Error ? err.message : t("No se pudieron guardar los cambios."));
    } finally {
      // Aunque una parte falle, la otra pudo guardarse: se recarga la sesión para mostrar lo vigente.
      await actualizar();
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={guardar}>
      <p className="ayuda">{t("Como administrador puedes cambiar el nombre y el logo. Los ve todo tu equipo.")}</p>
      <label className="campo">
        <span>{t("Nombre de la organización")}</span>
        <input value={nombre} onChange={(e) => { setNombre(e.target.value); setExito(false); }}
          required minLength={2} maxLength={120} />
      </label>
      <CampoLogo actual={org.logo} valor={logo} deshabilitado={enviando}
        onCambio={(v) => { setLogo(v); setExito(false); }} />
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {exito && <p className="mensaje mensaje--ok" role="status">{t("Cambios guardados.")}</p>}
      <button className="boton boton--ancho" type="submit" disabled={enviando || !hayCambios}>
        {enviando ? t("Guardando…") : t("Guardar organización")}
      </button>
    </form>
  );
}
