import { useState, type FormEvent } from "react";
import { api } from "./api";
import { FormOrganizacion } from "./componentes/FormOrganizacion";
import { Marco } from "./componentes/Marco";
import { ROLES } from "./formato";
import { useSesion } from "./sesion";

export default function Cuenta() {
  const { usuario, actualizar } = useSesion();
  const [claveActual, setClaveActual] = useState("");
  const [claveNueva, setClaveNueva] = useState("");
  const [repetir, setRepetir] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [exito, setExito] = useState(false);
  const [enviando, setEnviando] = useState(false);

  if (!usuario) return null;
  const forzado = usuario.debeCambiarClave;

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setExito(false);
    if (claveNueva !== repetir) {
      setError("Las contraseñas nuevas no coinciden.");
      return;
    }
    setEnviando(true);
    try {
      await api.cambiarClave(claveActual, claveNueva);
      await actualizar();
      setClaveActual("");
      setClaveNueva("");
      setRepetir("");
      if (forzado) window.location.hash = "#/inventario";
      else setExito(true);
    } catch (err) {
      setError(err instanceof Error ? err.message : "No se pudo cambiar la contraseña.");
    } finally {
      setEnviando(false);
    }
  }

  return (
    <Marco minima={forzado}>
    <div className="pagina">
      <div className="acceso acceso--ancho">
        <h1 className="acceso__titulo">{forzado ? "Crea tu contraseña" : "Mi cuenta"}</h1>

        {forzado ? (
          <p className="mensaje mensaje--aviso" role="status">
            Tu administrador te asignó una contraseña temporal. Crea una propia para continuar.
          </p>
        ) : (
          <dl className="datos">
            <div><dt>Nombre</dt><dd>{usuario.nombre}</dd></div>
            <div><dt>Correo</dt><dd>{usuario.email}</dd></div>
            <div><dt>Organización</dt><dd>{usuario.organizacion.nombre}</dd></div>
            <div><dt>Rol</dt><dd>{ROLES[usuario.rol].nombre}</dd></div>
          </dl>
        )}

        {!forzado && usuario.rol === "admin" && (
          <>
            <h2 className="seccion__titulo acceso__subtitulo">Organización</h2>
            <FormOrganizacion />
          </>
        )}

        <h2 className="seccion__titulo acceso__subtitulo">Cambiar contraseña</h2>
        <form className="formulario" onSubmit={enviar}>
          <label className="campo">
            <span>Contraseña actual</span>
            <input type="password" autoComplete="current-password" value={claveActual}
              onChange={(e) => setClaveActual(e.target.value)} required />
          </label>
          <label className="campo">
            <span>Contraseña nueva</span>
            <input type="password" autoComplete="new-password" value={claveNueva}
              onChange={(e) => setClaveNueva(e.target.value)} required minLength={10} maxLength={128} />
            <small className="ayuda">Mínimo 10 caracteres. Al cambiarla se cierran tus otras sesiones abiertas.</small>
          </label>
          <label className="campo">
            <span>Repite la contraseña nueva</span>
            <input type="password" autoComplete="new-password" value={repetir}
              onChange={(e) => setRepetir(e.target.value)} required />
          </label>
          {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
          {exito && <p className="mensaje mensaje--ok" role="status">Contraseña actualizada.</p>}
          <button className="boton boton--ancho" type="submit" disabled={enviando}>
            {enviando ? "Guardando…" : "Cambiar contraseña"}
          </button>
        </form>
      </div>
    </div>
    </Marco>
  );
}
