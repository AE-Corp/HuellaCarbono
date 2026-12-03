import { useCallback, useEffect, useState, type FormEvent } from "react";
import { api } from "./api";
import { Dialogo } from "./componentes/Dialogo";
import { Icono } from "./componentes/Icono";
import { Marco } from "./componentes/Marco";
import { formatoFechaHoraCorta } from "./formato";
import type { ConexionHerramienta, LlaveNueva } from "./tipos";

// Conexiones con herramientas externas (ERP, CRM, scripts, Zapier/Make/n8n). Spec: SPEC-conexiones.md
type Panel =
  | { tipo: "cerrado" }
  | { tipo: "nueva" }
  | { tipo: "renombrar"; conexion: ConexionHerramienta }
  | { tipo: "rotar"; conexion: ConexionHerramienta }
  | { tipo: "revocar"; conexion: ConexionHerramienta }
  | { tipo: "llave"; llave: LlaveNueva; nombre: string; rotada: boolean };

const mensajeDe = (e: unknown, defecto: string) => (e instanceof Error ? e.message : defecto);

function Copiable({ etiqueta, valor }: { etiqueta: string; valor: string }) {
  const [copiado, setCopiado] = useState(false);
  async function copiar() {
    try {
      await navigator.clipboard.writeText(valor);
      setCopiado(true);
      setTimeout(() => setCopiado(false), 2000);
    } catch {
      // Sin permiso de portapapeles: el texto sigue seleccionable a mano.
    }
  }
  return (
    <div className="campo">
      <span>{etiqueta}</span>
      <div className="copiable">
        <code className="copiable__valor">{valor}</code>
        <button type="button" className="boton boton--chico boton--secundario" onClick={copiar}>
          {copiado ? "Copiado" : "Copiar"}
        </button>
      </div>
    </div>
  );
}

function FormNombre({ inicial, textoBoton, guardar, onCancelar }: {
  inicial: string;
  textoBoton: string;
  guardar: (nombre: string) => Promise<void>;
  onCancelar: () => void;
}) {
  const [nombre, setNombre] = useState(inicial);
  const [error, setError] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setEnviando(true);
    try {
      await guardar(nombre);
    } catch (err) {
      setError(mensajeDe(err, "No se pudo guardar la conexión."));
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <label className="campo">
        <span>Nombre</span>
        <input value={nombre} onChange={(e) => setNombre(e.target.value)} required minLength={2} maxLength={60}
          placeholder="Por ejemplo: ERP SAP, Carpeta Drive facturas" autoFocus />
        <small className="ayuda">Aparece como autor en el historial de lo que envíe esta herramienta.</small>
      </label>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando}>
          {enviando ? "Guardando…" : textoBoton}
        </button>
        <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>
          Cancelar
        </button>
      </div>
    </form>
  );
}

function Confirmar({ texto, textoBoton, peligro, accion, onCancelar }: {
  texto: string;
  textoBoton: string;
  peligro?: boolean;
  accion: () => Promise<void>;
  onCancelar: () => void;
}) {
  const [error, setError] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);
  async function confirmar() {
    setError(null);
    setEnviando(true);
    try {
      await accion();
    } catch (err) {
      setError(mensajeDe(err, "No se pudo completar la acción."));
      setEnviando(false);
    }
  }
  return (
    <div className="formulario">
      <p>{texto}</p>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <div className="formulario__acciones">
        <button type="button" className={peligro ? "boton boton--ancho boton--peligro" : "boton boton--ancho"}
          onClick={confirmar} disabled={enviando}>
          {enviando ? "Procesando…" : textoBoton}
        </button>
        <button type="button" className="boton boton--secundario" onClick={onCancelar} disabled={enviando}>
          Cancelar
        </button>
      </div>
    </div>
  );
}

export default function Conexiones() {
  const [lista, setLista] = useState<ConexionHerramienta[]>([]);
  const [cargando, setCargando] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);
  const [panel, setPanel] = useState<Panel>({ tipo: "cerrado" });
  const cerrar = () => setPanel({ tipo: "cerrado" });
  const abrir = (p: Panel) => { setAviso(null); setPanel(p); };

  const cargar = useCallback(async () => {
    try {
      setLista(await api.conexiones());
      setError(null);
    } catch (e) {
      setError(mensajeDe(e, "No se pudo cargar la lista de conexiones."));
    } finally {
      setCargando(false);
    }
  }, []);

  useEffect(() => {
    cargar();
  }, [cargar]);

  const activas = lista.filter((c) => c.activa).length;
  const titulo = {
    cerrado: "",
    nueva: "Nueva conexión",
    renombrar: "Renombrar conexión",
    rotar: "Rotar la llave",
    revocar: "Revocar conexión",
    llave: "Llave de la conexión",
  }[panel.tipo];

  return (
    <Marco>
    <div className="pagina">
      <header className="encabezado">
        <div>
          <h1 className="cabecera__titulo">Conexiones</h1>
          <p className="cabecera__texto">
            Autoriza a una herramienta externa (ERP, CRM, base de datos, Zapier, Make, n8n) a enviar datos a tu
            organización. Cada conexión tiene su propia llave secreta.
          </p>
        </div>
        <div className="encabezado__acciones">
          <button className="boton" type="button" onClick={() => abrir({ tipo: "nueva" })}>
            <Icono nombre="mas" />
            Nueva conexión
          </button>
        </div>
      </header>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {aviso && <p className="mensaje mensaje--ok" role="status">{aviso}</p>}

      <section className="seccion" aria-labelledby="titulo-conexiones">
        <div className="seccion__barra">
          <h2 id="titulo-conexiones" className="seccion__titulo">
            Conexiones de tu organización
            <span className="seccion__contador">{activas} activas</span>
          </h2>
        </div>
        {cargando ? (
          <p className="vacio">Cargando conexiones…</p>
        ) : lista.length === 0 ? (
          <div className="tarjeta vacio-accion">
            <p className="vacio">Todavía no hay conexiones. Crea una para que una herramienta envíe datos automáticamente.</p>
            <button className="boton boton--secundario" type="button" onClick={() => abrir({ tipo: "nueva" })}>
              <Icono nombre="mas" />
              Nueva conexión
            </button>
          </div>
        ) : (
          <div className="tabla__envoltorio">
            <table className="tabla">
              <caption className="solo-lectores">Conexiones con herramientas externas</caption>
              <thead>
                <tr>
                  <th scope="col">Nombre</th>
                  <th scope="col">Llave</th>
                  <th scope="col">Estado</th>
                  <th scope="col">Creada</th>
                  <th scope="col">Último uso</th>
                  <th scope="col"><span className="solo-lectores">Acciones</span></th>
                </tr>
              </thead>
              <tbody>
                {lista.map((c) => (
                  <tr key={c.id}>
                    <td>{c.nombre}</td>
                    <td><code>{c.prefijo}…</code></td>
                    <td>
                      <span className={c.activa ? "estado estado--ok" : "estado estado--alerta"}>
                        {c.activa ? "Activa" : "Revocada"}
                      </span>
                    </td>
                    <td>{formatoFechaHoraCorta(c.creadoEn)}</td>
                    <td>{c.ultimoUso ? formatoFechaHoraCorta(c.ultimoUso) : "Nunca"}</td>
                    <td className="tabla__acciones">
                      {c.activa && (
                        <>
                          <button type="button" className="boton boton--chico boton--secundario"
                            aria-label={`Renombrar ${c.nombre}`} onClick={() => abrir({ tipo: "renombrar", conexion: c })}>
                            Renombrar
                          </button>
                          <button type="button" className="boton boton--chico boton--secundario"
                            aria-label={`Rotar la llave de ${c.nombre}`} onClick={() => abrir({ tipo: "rotar", conexion: c })}>
                            Rotar llave
                          </button>
                          <button type="button" className="boton boton--chico boton--secundario boton--peligro-suave"
                            aria-label={`Revocar ${c.nombre}`} onClick={() => abrir({ tipo: "revocar", conexion: c })}>
                            Revocar
                          </button>
                        </>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        <p className="ayuda">
          La herramienta envía la llave en la cabecera <code>Authorization: Bearer &lt;llave&gt;</code>. Para probarla,
          llama a <code>GET /entrada/ping</code>: responde con el nombre de tu organización.
        </p>
      </section>

      <Dialogo abierto={panel.tipo !== "cerrado"} onCerrar={cerrar} titulo={titulo}
        descripcion={panel.tipo === "llave" ? "Cópiala ahora: por seguridad no se volverá a mostrar." : undefined}>
        {panel.tipo === "nueva" && (
          <FormNombre inicial="" textoBoton="Crear conexión" onCancelar={cerrar}
            guardar={async (nombre) => {
              const llave = await api.crearConexion(nombre);
              setPanel({ tipo: "llave", llave, nombre: llave.nombre ?? nombre, rotada: false });
              cargar();
            }} />
        )}
        {panel.tipo === "renombrar" && (
          <FormNombre inicial={panel.conexion.nombre} textoBoton="Guardar" onCancelar={cerrar}
            guardar={async (nombre) => {
              await api.renombrarConexion(panel.conexion.id, nombre);
              setAviso("Nombre actualizado.");
              cerrar();
              cargar();
            }} />
        )}
        {panel.tipo === "rotar" && (
          <Confirmar
            texto={`Se creará una llave nueva para «${panel.conexion.nombre}» y la actual (${panel.conexion.prefijo}…) dejará de funcionar de inmediato. Tendrás que actualizarla en la herramienta.`}
            textoBoton="Rotar llave" onCancelar={cerrar}
            accion={async () => {
              const llave = await api.rotarConexion(panel.conexion.id);
              setPanel({ tipo: "llave", llave, nombre: panel.conexion.nombre, rotada: true });
              cargar();
            }} />
        )}
        {panel.tipo === "revocar" && (
          <Confirmar
            texto={`«${panel.conexion.nombre}» dejará de poder enviar datos y no se puede deshacer. Lo que ya envió se conserva.`}
            textoBoton="Revocar conexión" peligro onCancelar={cerrar}
            accion={async () => {
              await api.revocarConexion(panel.conexion.id);
              setAviso(`Se revocó la conexión «${panel.conexion.nombre}».`);
              cerrar();
              cargar();
            }} />
        )}
        {panel.tipo === "llave" && (
          <div className="formulario">
            <p className="mensaje mensaje--aviso" role="status">
              {panel.rotada
                ? `La llave anterior de «${panel.nombre}» ya no funciona.`
                : `Conexión «${panel.nombre}» creada.`}{" "}
              Guarda la llave en la herramienta: si la pierdes, rótala para obtener otra.
            </p>
            <Copiable etiqueta="URL" valor={panel.llave.urlBase} />
            <Copiable etiqueta="Llave secreta" valor={panel.llave.llave} />
            <Copiable etiqueta="Prueba con curl"
              valor={`curl -H "Authorization: Bearer ${panel.llave.llave}" ${panel.llave.urlBase}/ping`} />
            <div className="formulario__acciones">
              <button type="button" className="boton boton--ancho" onClick={cerrar}>Ya la guardé</button>
            </div>
          </div>
        )}
      </Dialogo>
    </div>
    </Marco>
  );
}
