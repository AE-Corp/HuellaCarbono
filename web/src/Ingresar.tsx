import { useState, type FormEvent } from "react";
import { Marca } from "./componentes/Marca";
import { SelectorIdioma } from "./componentes/SelectorIdioma";
import { SelectorTema } from "./componentes/SelectorTema";
import { useSesion } from "./sesion";
import { t } from "./i18n";

export default function Ingresar() {
  const { ingresar } = useSesion();
  const [email, setEmail] = useState("");
  const [clave, setClave] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setEnviando(true);
    try {
      await ingresar(email, clave);
      window.location.hash = "#/inventario";
    } catch (err) {
      setError(err instanceof Error ? err.message : t("No se pudo ingresar."));
      setClave("");
    } finally {
      setEnviando(false);
    }
  }

  return (
    <div className="pagina">
      <header className="inicio__cabecera">
        <Marca />
        <div className="preferencias">
          <SelectorTema className="tema--compacto" />
          <SelectorIdioma />
        </div>
      </header>
      <main className="acceso">
        <h1 className="acceso__titulo">{t("Ingresar")}</h1>
        <p className="acceso__texto">{t("Entra con tu cuenta para ver el inventario de tu organización.")}</p>

        <form className="formulario" onSubmit={enviar}>
          <label className="campo">
            <span>{t("Correo")}</span>
            <input
              type="email"
              autoComplete="username"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              required
            />
          </label>
          <label className="campo">
            <span>{t("Contraseña")}</span>
            <input
              type="password"
              autoComplete="current-password"
              value={clave}
              onChange={(e) => setClave(e.target.value)}
              required
            />
          </label>
          {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
          <button className="boton boton--ancho" type="submit" disabled={enviando}>
            {enviando ? t("Ingresando…") : t("Ingresar")}
          </button>
        </form>

        <p className="acceso__alterno">
          {t("¿Todavía no tienes cuenta?")} <a href="#/registro">{t("Crear una cuenta")}</a>
        </p>
        <p className="acceso__alterno">
          {t("Si olvidaste tu contraseña, pide a un administrador de tu organización que la restablezca.")}
        </p>
      </main>
    </div>
  );
}
