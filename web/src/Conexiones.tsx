import { useCallback, useEffect, useState, type FormEvent } from "react";
import { api } from "./api";
import { Dialogo } from "./componentes/Dialogo";
import { EjemplosEnvio } from "./componentes/EjemplosEnvio";
import { FormLectura } from "./componentes/FormLectura";
import { CONTACTO, EstadoConexion, EtiquetaSincronizacion } from "./componentes/EstadoConexion";
import { Icono } from "./componentes/Icono";
import { Marco } from "./componentes/Marco";
import { formatoFechaHoraCorta, formatoHace } from "./formato";
import type { ConexionHerramienta, LlaveNueva } from "./tipos";

// Conexiones con herramientas externas (ERP, CRM, scripts, Zapier/Make/n8n).
type Panel =
  | { tipo: "cerrado" }
  | { tipo: "nueva"; modo?: "envio" | "lectura" }   // sin modo: se elige el tipo
  | { tipo: "editarLectura"; conexion: ConexionHerramienta }
  | { tipo: "estado"; conexion: ConexionHerramienta }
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
  const cerrar = () => {
    // Al cerrar el panel de estado, la tabla toma lo último que se vio en él.
    if (panel.tipo === "estado") cargar();
    setPanel({ tipo: "cerrado" });
  };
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
  const [sincronizando, setSincronizando] = useState(false);

  // El botón no envía nada por sí mismo: deja una solicitud que cada herramienta toma en su próxima consulta.
  async function sincronizar(conexiones: ConexionHerramienta[]) {
    setAviso(null);
    setError(null);
    setSincronizando(true);
    const fallidas: string[] = [];
    for (const c of conexiones) {
      try {
        await api.sincronizarConexion(c.id);
      } catch (e) {
        fallidas.push(`«${c.nombre}»: ${mensajeDe(e, "no se pudo pedir")}`);
      }
    }
    setSincronizando(false);
    const pedidas = conexiones.length - fallidas.length;
    if (pedidas > 0)
      setAviso(conexiones.length === 1
        ? conexiones[0].tipo === "lectura"
          ? `Huella está leyendo «${conexiones[0].nombre}». Sigue el avance en «Ver estado».`
          : `Se pidió sincronizar «${conexiones[0].nombre}». La herramienta lo hará en su próxima consulta; sigue el avance en «Ver estado».`
        : `Se pidió sincronizar ${pedidas} conexiones. Las de lectura las lee Huella al momento; las de envío, cada herramienta en su próxima consulta.`);
    if (fallidas.length > 0) setError(`No se pudo pedir la sincronización de ${fallidas.join("; ")}.`);
  }
  const titulo = {
    cerrado: "",
    nueva: panel.tipo === "nueva" && panel.modo === "lectura" ? "Nueva conexión: Huella lee la base"
      : panel.tipo === "nueva" && panel.modo === "envio" ? "Nueva conexión: la herramienta envía" : "Nueva conexión",
    editarLectura: panel.tipo === "editarLectura" ? `Acceso de «${panel.conexion.nombre}»` : "",
    estado: panel.tipo === "estado" ? `Estado de «${panel.conexion.nombre}»` : "",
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
            Conecta las fuentes de tus facturas: una herramienta externa (ERP, script, Zapier, Make, n8n) que envía
            con su propia llave secreta, o una base de datos que Huella lee por sí misma.
          </p>
        </div>
        <div className="encabezado__acciones">
          {activas > 0 && (
            <button className="boton boton--secundario" type="button" disabled={sincronizando}
              onClick={() => sincronizar(lista.filter((c) => c.activa))}>
              {sincronizando ? "Pidiendo…" : activas === 1 ? "Sincronizar" : "Sincronizar todas"}
            </button>
          )}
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
                  <th scope="col">Tipo</th>
                  <th scope="col">Conexión</th>
                  <th scope="col">Sincronización</th>
                  <th scope="col">Creada</th>
                  <th scope="col">Último contacto</th>
                  <th scope="col"><span className="solo-lectores">Acciones</span></th>
                </tr>
              </thead>
              <tbody>
                {lista.map((c) => (
                  <tr key={c.id}>
                    <td>{c.nombre}</td>
                    <td>
                      {c.tipo === "lectura"
                        ? <>Huella lee <span className="conexiones__detalle">{c.lectura?.host}</span></>
                        : <>Envía <code className="conexiones__detalle">{c.prefijo}…</code></>}
                    </td>
                    <td>
                      <span className={`estado ${CONTACTO[c.estadoConexion].tono}`}>{CONTACTO[c.estadoConexion].nombre}</span>
                    </td>
                    <td><EtiquetaSincronizacion s={c.sincronizacion} /></td>
                    <td>{formatoFechaHoraCorta(c.creadoEn)}</td>
                    <td title={c.ultimoUso ? formatoFechaHoraCorta(c.ultimoUso) : undefined}>
                      {c.ultimoUso ? formatoHace(c.ultimoUso) : "Nunca"}
                    </td>
                    <td className="tabla__acciones">
                      <button type="button" className="boton boton--chico"
                        aria-label={`Ver el estado de ${c.nombre}`} onClick={() => abrir({ tipo: "estado", conexion: c })}>
                        Ver estado
                      </button>
                      {c.activa && (
                        <>
                          <button type="button" className="boton boton--chico boton--secundario" disabled={sincronizando}
                            aria-label={`Sincronizar ${c.nombre}`} onClick={() => sincronizar([c])}>
                            Sincronizar
                          </button>
                          <button type="button" className="boton boton--chico boton--secundario"
                            aria-label={`Renombrar ${c.nombre}`} onClick={() => abrir({ tipo: "renombrar", conexion: c })}>
                            Renombrar
                          </button>
                          {c.tipo === "lectura" ? (
                            <button type="button" className="boton boton--chico boton--secundario"
                              aria-label={`Editar el acceso de ${c.nombre}`} onClick={() => abrir({ tipo: "editarLectura", conexion: c })}>
                              Editar acceso
                            </button>
                          ) : (
                            <button type="button" className="boton boton--chico boton--secundario"
                              aria-label={`Rotar la llave de ${c.nombre}`} onClick={() => abrir({ tipo: "rotar", conexion: c })}>
                              Rotar llave
                            </button>
                          )}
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
          llama a <code>GET /entrada/ping</code>: responde con el nombre de tu organización. Para ver la sincronización,
          la herramienta informa qué facturas tiene en <code>POST /entrada/inventario</code>. Lo que llega se ve en{" "}
          <a href="#/entregas">Facturas recibidas</a>.
        </p>
      </section>

      <Dialogo abierto={panel.tipo !== "cerrado"} onCerrar={cerrar} titulo={titulo}
        variante={panel.tipo === "estado" || panel.tipo === "editarLectura" || (panel.tipo === "nueva" && panel.modo === "lectura")
          ? "lateral" : "centro"}
        descripcion={panel.tipo === "llave" ? "Cópiala ahora: por seguridad no se volverá a mostrar."
          : panel.tipo === "estado" ? "Contacto de la herramienta y comparación entre lo que tiene la fuente y lo que recibió Huella." : undefined}>
        {panel.tipo === "estado" && <EstadoConexion conexionId={panel.conexion.id} />}
        {panel.tipo === "nueva" && !panel.modo && (
          <div className="conexiones__tipos">
            <button type="button" className="conexiones__tipo" onClick={() => setPanel({ tipo: "nueva", modo: "envio" })}>
              <strong>La herramienta envía</strong>
              <span>Un ERP, script, Zapier, Make o n8n envía las facturas con una llave secreta. Sirve aunque la base
                esté dentro de la red de la empresa.</span>
            </button>
            <button type="button" className="conexiones__tipo" onClick={() => setPanel({ tipo: "nueva", modo: "lectura" })}>
              <strong>Huella lee la base de datos</strong>
              <span>Das un acceso de solo lectura a una base PostgreSQL publicada en internet y Huella lee las facturas
                sola, cada cierto tiempo. No hay que instalar nada.</span>
            </button>
          </div>
        )}
        {panel.tipo === "nueva" && panel.modo === "lectura" && (
          <FormLectura modo="crear" onCancelar={cerrar}
            onGuardado={(nombre) => {
              setPanel({ tipo: "cerrado" });
              setAviso(`Conexión «${nombre}» creada. Huella hace la primera lectura en unos segundos.`);
              cargar();
            }} />
        )}
        {panel.tipo === "editarLectura" && panel.conexion.lectura && (
          <FormLectura modo="editar" conexionId={panel.conexion.id} actual={panel.conexion.lectura} onCancelar={cerrar}
            onGuardado={() => {
              setPanel({ tipo: "cerrado" });
              setAviso(`Acceso de «${panel.conexion.nombre}» actualizado. Huella vuelve a leer en unos segundos.`);
              cargar();
            }} />
        )}
        {panel.tipo === "nueva" && panel.modo === "envio" && (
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
            <details className="ejemplos__desplegable" open>
              <summary>Cómo enviar facturas</summary>
              <EjemplosEnvio urlBase={panel.llave.urlBase} llave={panel.llave.llave} />
            </details>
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
