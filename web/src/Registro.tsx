import { useState, type FormEvent } from "react";
import { Marca } from "./componentes/Marca";
import { SelectorIdioma } from "./componentes/SelectorIdioma";
import { SelectorTema } from "./componentes/SelectorTema";
import { PAISES } from "./formato";
import { useSesion } from "./sesion";
import { t } from "./i18n";

export default function Registro() {
  const { registrar } = useSesion();
  const [organizacion, setOrganizacion] = useState("");
  const [pais, setPais] = useState("CL");
  const [nombre, setNombre] = useState("");
  const [email, setEmail] = useState("");
  const [clave, setClave] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setEnviando(true);
    try {
      await registrar({ organizacion, pais, nombre, email, clave });
      window.location.hash = "#/inventario";
    } catch (err) {
      setError(err instanceof Error ? err.message : t("No se pudo crear la cuenta."));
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
        <h1 className="acceso__titulo">{t("Crear una cuenta")}</h1>
        <p className="acceso__texto">
          {t("Se crea tu organización y tú quedas como administrador. Después podrás agregar a tu equipo. Cada organización ve solo su propia información.")}
        </p>

        <form className="formulario" onSubmit={enviar}>
          <label className="campo">
            <span>{t("Nombre de la organización")}</span>
            <input value={organizacion} onChange={(e) => setOrganizacion(e.target.value)} required maxLength={120} />
          </label>
          <label className="campo">
            <span>{t("País")}</span>
            <select value={pais} onChange={(e) => setPais(e.target.value)}>
              {PAISES.map(([codigo, nombrePais]) => (
                <option key={codigo} value={codigo}>{nombrePais}</option>
              ))}
            </select>
            <small className="ayuda">
              {t("Los factores de emisión de ejemplo incluidos cubren solo Chile. Para otros países habrá que cargar factores propios.")}
            </small>
          </label>
          <label className="campo">
            <span>{t("Tu nombre")}</span>
            <input autoComplete="name" value={nombre} onChange={(e) => setNombre(e.target.value)} required maxLength={100} />
          </label>
          <label className="campo">
            <span>{t("Correo")}</span>
            <input type="email" autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} required />
          </label>
          <label className="campo">
            <span>{t("Contraseña")}</span>
            <input
              type="password"
              autoComplete="new-password"
              value={clave}
              onChange={(e) => setClave(e.target.value)}
              required
              minLength={10}
              maxLength={128}
            />
            <small className="ayuda">{t("Mínimo 10 caracteres.")}</small>
          </label>
          {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
          <button className="boton boton--ancho" type="submit" disabled={enviando}>
            {enviando ? t("Creando cuenta…") : t("Crear cuenta")}
          </button>
        </form>

        <p className="acceso__alterno">
          {t("¿Ya tienes cuenta?")} <a href="#/ingresar">{t("Ingresar")}</a>
        </p>
      </main>
    </div>
  );
}
