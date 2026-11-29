import { useCallback, useEffect, useState, type FormEvent } from "react";
import { api } from "./api";
import { BarraCuenta } from "./componentes/BarraCuenta";
import { ROLES, formatoFechaHora } from "./formato";
import { useSesion } from "./sesion";
import type { Rol, UsuarioOrg } from "./tipos";

type Panel =
  | { tipo: "nuevo" }
  | { tipo: "editar"; usuario: UsuarioOrg }
  | { tipo: "clave"; usuario: UsuarioOrg };

const ORDEN_ROLES: Rol[] = ["admin", "analista", "revisor", "auditor"];

function SelectorRol({ valor, onCambio }: { valor: Rol; onCambio: (rol: Rol) => void }) {
  return (
    <label className="campo">
      <span>Rol</span>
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

function FormNuevo({ onListo }: { onListo: (aviso: string) => void }) {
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
      onListo("Usuario creado. Entrégale la contraseña temporal por un canal seguro: tendrá que cambiarla al ingresar.");
    } catch (err) {
      setError(mensajeDe(err, "No se pudo crear el usuario."));
    } finally {
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <label className="campo">
        <span>Nombre</span>
        <input value={nombre} onChange={(e) => setNombre(e.target.value)} required maxLength={100} />
      </label>
      <label className="campo">
        <span>Correo</span>
        <input type="email" autoComplete="off" value={email} onChange={(e) => setEmail(e.target.value)} required />
      </label>
      <SelectorRol valor={rol} onCambio={setRol} />
      <label className="campo">
        <span>Contraseña temporal</span>
        <input type="text" autoComplete="off" value={clave} onChange={(e) => setClave(e.target.value)}
          required minLength={10} maxLength={128} />
        <small className="ayuda">Mínimo 10 caracteres. La persona deberá cambiarla en su primer ingreso.</small>
      </label>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <button className="boton boton--ancho" type="submit" disabled={enviando}>
        {enviando ? "Creando…" : "Crear usuario"}
      </button>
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
      onListo("Cambios guardados. Si cambiaste el rol o el estado, sus sesiones abiertas se cierran.");
    } catch (err) {
      setError(mensajeDe(err, "No se pudo guardar."));
    } finally {
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <p className="formulario__dato">{usuario.email}</p>
      <label className="campo">
        <span>Nombre</span>
        <input value={nombre} onChange={(e) => setNombre(e.target.value)} required maxLength={100} />
      </label>
      <SelectorRol valor={rol} onCambio={setRol} />
      <label className="campo campo--casilla">
        <input type="checkbox" checked={activo} onChange={(e) => setActivo(e.target.checked)} />
        <span>Cuenta activa</span>
      </label>
      {esYo && (
        <p className="mensaje mensaje--aviso">
          Estás editando tu propia cuenta. Si cambias tu rol o la desactivas, tendrás que volver a ingresar.
        </p>
      )}
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando}>
          {enviando ? "Guardando…" : "Guardar cambios"}
        </button>
        <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>
          Cancelar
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
      onListo(`Contraseña restablecida para ${usuario.nombre}. Tendrá que cambiarla al ingresar.`);
    } catch (err) {
      setError(mensajeDe(err, "No se pudo restablecer la contraseña."));
    } finally {
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <p className="formulario__dato">{usuario.email}</p>
      <label className="campo">
        <span>Contraseña temporal nueva</span>
        <input type="text" autoComplete="off" value={clave} onChange={(e) => setClave(e.target.value)}
          required minLength={10} maxLength={128} />
        <small className="ayuda">
          Se cerrarán sus sesiones abiertas y tendrá que crear una contraseña propia al ingresar.
        </small>
      </label>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando}>
          {enviando ? "Guardando…" : "Restablecer contraseña"}
        </button>
        <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>
          Cancelar
        </button>
      </div>
    </form>
  );
}

export default function Usuarios() {
  const { usuario: yo } = useSesion();
  const [lista, setLista] = useState<UsuarioOrg[]>([]);
  const [panel, setPanel] = useState<Panel>({ tipo: "nuevo" });
  const [cargando, setCargando] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);

  const cargar = useCallback(async () => {
    try {
      setLista(await api.usuarios());
      setError(null);
    } catch (e) {
      setError(mensajeDe(e, "No se pudo cargar la lista de usuarios."));
    } finally {
      setCargando(false);
    }
  }, []);

  useEffect(() => {
    cargar();
  }, [cargar]);

  const listo = (mensaje: string) => {
    setAviso(mensaje);
    setPanel({ tipo: "nuevo" });
    cargar();
  };

  const titulo =
    panel.tipo === "nuevo" ? "Nuevo usuario"
    : panel.tipo === "editar" ? `Editar a ${panel.usuario.nombre}`
    : `Restablecer contraseña de ${panel.usuario.nombre}`;

  return (
    <div className="pagina">
      <BarraCuenta />
      <header className="cabecera">
        <div>
          <h1 className="cabecera__titulo">Usuarios</h1>
          <p className="cabecera__texto">Las personas de tu organización y lo que pueden hacer en el inventario.</p>
        </div>
      </header>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {aviso && <p className="mensaje mensaje--ok" role="status">{aviso}</p>}

      <div className="columnas">
        <section aria-labelledby="titulo-lista">
          <h2 id="titulo-lista" className="seccion__titulo">Equipo</h2>
          {cargando ? (
            <p className="vacio">Cargando usuarios…</p>
          ) : (
            <div className="tabla__envoltorio">
              <table className="tabla">
                <caption className="solo-lectores">Usuarios de la organización</caption>
                <thead>
                  <tr>
                    <th scope="col">Persona</th>
                    <th scope="col">Rol</th>
                    <th scope="col">Estado</th>
                    <th scope="col">Último acceso</th>
                    <th scope="col"><span className="solo-lectores">Acciones</span></th>
                  </tr>
                </thead>
                <tbody>
                  {lista.map((u) => (
                    <tr
                      key={u.id}
                      className={
                        (panel.tipo !== "nuevo" && panel.usuario.id === u.id) ? "tabla__fila--editando" : undefined
                      }
                    >
                      <td>
                        {u.nombre}
                        <small className="categoria__alcance">{u.email}</small>
                      </td>
                      <td>{ROLES[u.rol].nombre}</td>
                      <td>
                        {!u.activo ? (
                          <span className="estado estado--alerta">Desactivada</span>
                        ) : u.debeCambiarClave ? (
                          <span className="estado">Clave temporal</span>
                        ) : (
                          <span className="estado estado--ok">Activa</span>
                        )}
                      </td>
                      <td>{formatoFechaHora(u.ultimoAcceso)}</td>
                      <td className="tabla__acciones">
                        <button type="button" className="boton boton--chico boton--secundario"
                          aria-label={`Editar a ${u.nombre}`}
                          onClick={() => { setAviso(null); setPanel({ tipo: "editar", usuario: u }); }}>
                          Editar
                        </button>
                        <button type="button" className="boton boton--chico boton--secundario"
                          aria-label={`Restablecer contraseña de ${u.nombre}`}
                          onClick={() => { setAviso(null); setPanel({ tipo: "clave", usuario: u }); }}>
                          Restablecer clave
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>

        <aside aria-labelledby="titulo-panel">
          <h2 id="titulo-panel" className="seccion__titulo">{titulo}</h2>
          {panel.tipo === "nuevo" && <FormNuevo key="nuevo" onListo={listo} />}
          {panel.tipo === "editar" && (
            <FormEditar key={`e-${panel.usuario.id}`} usuario={panel.usuario} esYo={panel.usuario.id === yo?.id}
              onListo={listo} onCancelar={() => setPanel({ tipo: "nuevo" })} />
          )}
          {panel.tipo === "clave" && (
            <FormClave key={`c-${panel.usuario.id}`} usuario={panel.usuario}
              onListo={listo} onCancelar={() => setPanel({ tipo: "nuevo" })} />
          )}
        </aside>
      </div>
    </div>
  );
}
