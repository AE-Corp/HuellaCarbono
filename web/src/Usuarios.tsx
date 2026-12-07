import { useCallback, useEffect, useState, type FormEvent } from "react";
import { api } from "./api";
import { Dialogo } from "./componentes/Dialogo";
import { Icono } from "./componentes/Icono";
import { Marco } from "./componentes/Marco";
import { Paginacion } from "./componentes/Paginacion";
import { usePaginacion } from "./componentes/usePaginacion";
import { ROLES, formatoFechaHora } from "./formato";
import { useSesion } from "./sesion";
import type { Rol, UsuarioOrg } from "./tipos";
import { t } from "./i18n";

// El formulario se abre en un panel lateral; "cerrado" deja la tabla sola a todo el ancho.
type Panel =
  | { tipo: "cerrado" }
  | { tipo: "nuevo" }
  | { tipo: "editar"; usuario: UsuarioOrg }
  | { tipo: "clave"; usuario: UsuarioOrg };

const ORDEN_ROLES: Rol[] = ["admin", "analista", "revisor", "auditor"];

function SelectorRol({ valor, onCambio }: { valor: Rol; onCambio: (rol: Rol) => void }) {
  return (
    <label className="campo">
      <span>{t("Rol")}</span>
      <select value={valor} onChange={(e) => onCambio(e.target.value as Rol)}>
        {ORDEN_ROLES.map((r) => (
          <option key={r} value={r}>{ROLES[r].nombre}</option>
        ))}
      </select>
      <small className="ayuda">{ROLES[valor].descripcion}</small>
    </label>
  );
}

const mensajeDe = (e: unknown, defecto: string) => (e instanceof Error ? e.message : defecto);

function FormNuevo({ onListo, onCancelar }: { onListo: (aviso: string) => void; onCancelar: () => void }) {
  const [nombre, setNombre] = useState("");
  const [email, setEmail] = useState("");
  const [rol, setRol] = useState<Rol>("analista");
  const [clave, setClave] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setEnviando(true);
    try {
      await api.crearUsuario({ nombre, email, rol, claveTemporal: clave });
      onListo(t("Usuario creado. Entrégale la contraseña temporal por un canal seguro: tendrá que cambiarla al ingresar."));
    } catch (err) {
      setError(mensajeDe(err, t("No se pudo crear el usuario.")));
    } finally {
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <label className="campo">
        <span>{t("Nombre")}</span>
        <input value={nombre} onChange={(e) => setNombre(e.target.value)} required maxLength={100} />
      </label>
      <label className="campo">
        <span>{t("Correo")}</span>
        <input type="email" autoComplete="off" value={email} onChange={(e) => setEmail(e.target.value)} required />
      </label>
      <SelectorRol valor={rol} onCambio={setRol} />
      <label className="campo">
        <span>{t("Contraseña temporal")}</span>
        <input type="text" autoComplete="off" value={clave} onChange={(e) => setClave(e.target.value)}
          required minLength={10} maxLength={128} />
        <small className="ayuda">{t("Mínimo 10 caracteres. La persona deberá cambiarla en su primer ingreso.")}</small>
      </label>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando}>
          {enviando ? t("Creando…") : t("Crear usuario")}
        </button>
        <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>
          {t("Cancelar")}
        </button>
      </div>
    </form>
  );
}

function FormEditar({ usuario, esYo, onListo, onCancelar }: {
  usuario: UsuarioOrg; esYo: boolean; onListo: (aviso: string) => void; onCancelar: () => void;
}) {
  const [nombre, setNombre] = useState(usuario.nombre);
  const [rol, setRol] = useState<Rol>(usuario.rol);
  const [activo, setActivo] = useState(usuario.activo);
  const [error, setError] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setEnviando(true);
    try {
      await api.editarUsuario(usuario.id, { nombre, rol, activo });
      onListo(t("Cambios guardados. Si cambiaste el rol o el estado, sus sesiones abiertas se cierran."));
    } catch (err) {
      setError(mensajeDe(err, t("No se pudo guardar.")));
    } finally {
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <p className="formulario__dato">{usuario.email}</p>
      <label className="campo">
        <span>{t("Nombre")}</span>
        <input value={nombre} onChange={(e) => setNombre(e.target.value)} required maxLength={100} />
      </label>
      <SelectorRol valor={rol} onCambio={setRol} />
      <label className="campo campo--casilla">
        <input type="checkbox" checked={activo} onChange={(e) => setActivo(e.target.checked)} />
        <span>{t("Cuenta activa")}</span>
      </label>
      {esYo && (
        <p className="mensaje mensaje--aviso">
          {t("Estás editando tu propia cuenta. Si cambias tu rol o la desactivas, tendrás que volver a ingresar.")}
        </p>
      )}
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando}>
          {enviando ? t("Guardando…") : t("Guardar cambios")}
        </button>
        <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>
          {t("Cancelar")}
        </button>
      </div>
    </form>
  );
}

function FormClave({ usuario, onListo, onCancelar }: {
  usuario: UsuarioOrg; onListo: (aviso: string) => void; onCancelar: () => void;
}) {
  const [clave, setClave] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setEnviando(true);
    try {
      await api.restablecerClave(usuario.id, clave);
      onListo(t("Contraseña restablecida para {nombre}. Tendrá que cambiarla al ingresar.", { nombre: usuario.nombre }));
    } catch (err) {
      setError(mensajeDe(err, t("No se pudo restablecer la contraseña.")));
    } finally {
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <p className="formulario__dato">{usuario.email}</p>
      <label className="campo">
        <span>{t("Contraseña temporal nueva")}</span>
        <input type="text" autoComplete="off" value={clave} onChange={(e) => setClave(e.target.value)}
          required minLength={10} maxLength={128} />
        <small className="ayuda">
          {t("Se cerrarán sus sesiones abiertas y tendrá que crear una contraseña propia al ingresar.")}
        </small>
      </label>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando}>
          {enviando ? t("Guardando…") : t("Restablecer contraseña")}
        </button>
        <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>
          {t("Cancelar")}
        </button>
      </div>
    </form>
  );
}

export default function Usuarios() {
  const { usuario: yo } = useSesion();
  const [lista, setLista] = useState<UsuarioOrg[]>([]);
  const paginacion = usePaginacion(lista);
  const [panel, setPanel] = useState<Panel>({ tipo: "cerrado" });
  const cerrar = () => setPanel({ tipo: "cerrado" });
  const [cargando, setCargando] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);

  const cargar = useCallback(async () => {
    try {
      setLista(await api.usuarios());
      setError(null);
    } catch (e) {
      setError(mensajeDe(e, t("No se pudo cargar la lista de usuarios.")));
    } finally {
      setCargando(false);
    }
  }, []);

  useEffect(() => {
    cargar();
  }, [cargar]);

  const listo = (mensaje: string) => {
    setAviso(mensaje);
    cerrar();
    cargar();
  };

  const titulo =
    panel.tipo === "editar" ? t("Editar a {nombre}", { nombre: panel.usuario.nombre })
    : panel.tipo === "clave" ? t("Restablecer contraseña de {nombre}", { nombre: panel.usuario.nombre })
    : t("Nuevo usuario");

  return (
    <Marco>
    <div className="pagina">
      <header className="encabezado">
        <div>
          <h1 className="cabecera__titulo">{t("Usuarios")}</h1>
          <p className="cabecera__texto">{t("Las personas de tu organización y lo que pueden hacer en el inventario.")}</p>
        </div>
        <div className="encabezado__acciones">
          <button className="boton" type="button" onClick={() => { setAviso(null); setPanel({ tipo: "nuevo" }); }}>
            <Icono nombre="mas" />
            {t("Nuevo usuario")}
          </button>
        </div>
      </header>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {aviso && <p className="mensaje mensaje--ok" role="status">{aviso}</p>}

      <section className="seccion" aria-labelledby="titulo-lista">
          <div className="seccion__barra">
            <h2 id="titulo-lista" className="seccion__titulo">
              {t("Equipo")}
              <span className="seccion__contador">{lista.length}</span>
            </h2>
          </div>
          {cargando ? (
            <p className="vacio">{t("Cargando usuarios…")}</p>
          ) : (
            <>
            <div ref={paginacion.arriba} className="tabla__envoltorio tabla__envoltorio--paginada">
              <table className="tabla">
                <caption className="solo-lectores">{t("Usuarios de la organización")}</caption>
                <thead>
                  <tr>
                    <th scope="col">{t("Persona")}</th>
                    <th scope="col">{t("Rol")}</th>
                    <th scope="col">{t("Estado")}</th>
                    <th scope="col">{t("Último acceso")}</th>
                    <th scope="col"><span className="solo-lectores">{t("Acciones")}</span></th>
                  </tr>
                </thead>
                <tbody>
                  {paginacion.visibles.map((u) => (
                    <tr
                      key={u.id}
                      className={
                        ((panel.tipo === "editar" || panel.tipo === "clave") && panel.usuario.id === u.id)
                          ? "tabla__fila--editando" : undefined
                      }
                    >
                      <td>
                        {u.nombre}
                        <small className="categoria__alcance">{u.email}</small>
                      </td>
                      <td>{ROLES[u.rol].nombre}</td>
                      <td>
                        {!u.activo ? (
                          <span className="estado estado--alerta">{t("Desactivada")}</span>
                        ) : u.debeCambiarClave ? (
                          <span className="estado">{t("Clave temporal")}</span>
                        ) : (
                          <span className="estado estado--ok">{t("Activa")}</span>
                        )}
                      </td>
                      <td className="usuarios__acceso">{formatoFechaHora(u.ultimoAcceso)}</td>
                      <td className="tabla__acciones">
                        <button type="button" className="boton boton--chico boton--secundario"
                          aria-label={t("Editar a {nombre}", { nombre: u.nombre })}
                          onClick={() => { setAviso(null); setPanel({ tipo: "editar", usuario: u }); }}>
                          {t("Editar")}
                        </button>
                        <button type="button" className="boton boton--chico boton--secundario"
                          aria-label={t("Restablecer contraseña de {nombre}", { nombre: u.nombre })}
                          onClick={() => { setAviso(null); setPanel({ tipo: "clave", usuario: u }); }}>
                          {t("Restablecer clave")}
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <Paginacion etiqueta={t("Páginas de usuarios")} {...paginacion.props} />
            </>
          )}
      </section>

      <Dialogo abierto={panel.tipo !== "cerrado"} onCerrar={cerrar} titulo={titulo} variante="lateral">
        {panel.tipo === "nuevo" && <FormNuevo key="nuevo" onListo={listo} onCancelar={cerrar} />}
        {panel.tipo === "editar" && (
          <FormEditar key={`e-${panel.usuario.id}`} usuario={panel.usuario} esYo={panel.usuario.id === yo?.id}
            onListo={listo} onCancelar={cerrar} />
        )}
        {panel.tipo === "clave" && (
          <FormClave key={`c-${panel.usuario.id}`} usuario={panel.usuario} onListo={listo} onCancelar={cerrar} />
        )}
      </Dialogo>
    </div>
    </Marco>
  );
}
