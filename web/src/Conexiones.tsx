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
import { t, tj } from "./i18n";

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
          {copiado ? t("Copiado") : t("Copiar")}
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
      setError(mensajeDe(err, t("No se pudo guardar la conexión.")));
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <label className="campo">
        <span>{t("Nombre")}</span>
        <input value={nombre} onChange={(e) => setNombre(e.target.value)} required minLength={2} maxLength={60}
          placeholder={t("Por ejemplo: ERP SAP, Carpeta Drive facturas")} autoFocus />
        <small className="ayuda">{t("Aparece como autor en el historial de lo que envíe esta herramienta.")}</small>
      </label>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando}>
          {enviando ? t("Guardando…") : textoBoton}
        </button>
        <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>
          {t("Cancelar")}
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
      setError(mensajeDe(err, t("No se pudo completar la acción.")));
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
          {enviando ? t("Procesando…") : textoBoton}
        </button>
        <button type="button" className="boton boton--secundario" onClick={onCancelar} disabled={enviando}>
          {t("Cancelar")}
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
      setError(mensajeDe(e, t("No se pudo cargar la lista de conexiones.")));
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
        fallidas.push(`«${c.nombre}»: ${mensajeDe(e, t("no se pudo pedir"))}`);
      }
    }
    setSincronizando(false);
    const pedidas = conexiones.length - fallidas.length;
    if (pedidas > 0)
      setAviso(conexiones.length === 1
        ? conexiones[0].tipo === "lectura"
          ? t("Huella está leyendo «{nombre}». Sigue el avance en «Ver estado».", { nombre: conexiones[0].nombre })
          : t("Se pidió sincronizar «{nombre}». La herramienta lo hará en su próxima consulta; sigue el avance en «Ver estado».", { nombre: conexiones[0].nombre })
        : t("Se pidió sincronizar {n} conexiones. Las de lectura las lee Huella al momento; las de envío, cada herramienta en su próxima consulta.", { n: pedidas }));
    if (fallidas.length > 0) setError(t("No se pudo pedir la sincronización de {lista}.", { lista: fallidas.join("; ") }));
  }
  const titulo = {
    cerrado: "",
    nueva: panel.tipo === "nueva" && panel.modo === "lectura" ? t("Nueva conexión: Huella lee la base")
      : panel.tipo === "nueva" && panel.modo === "envio" ? t("Nueva conexión: la herramienta envía") : t("Nueva conexión"),
    editarLectura: panel.tipo === "editarLectura" ? t("Acceso de «{nombre}»", { nombre: panel.conexion.nombre }) : "",
    estado: panel.tipo === "estado" ? t("Estado de «{nombre}»", { nombre: panel.conexion.nombre }) : "",
    renombrar: t("Renombrar conexión"),
    rotar: t("Rotar la llave"),
    revocar: t("Revocar conexión"),
    llave: t("Llave de la conexión"),
  }[panel.tipo];

  return (
    <Marco>
    <div className="pagina">
      <header className="encabezado">
        <div>
          <h1 className="cabecera__titulo">{t("Conexiones")}</h1>
          <p className="cabecera__texto">
            {t("Conecta las fuentes de tus facturas: una herramienta externa (ERP, script, Zapier, Make, n8n) que envía con su propia llave secreta, o una base de datos que Huella lee por sí misma.")}
          </p>
        </div>
        <div className="encabezado__acciones">
          {activas > 0 && (
            <button className="boton boton--secundario" type="button" disabled={sincronizando}
              onClick={() => sincronizar(lista.filter((c) => c.activa))}>
              {sincronizando ? t("Pidiendo…") : activas === 1 ? t("Sincronizar") : t("Sincronizar todas")}
            </button>
          )}
          <button className="boton" type="button" onClick={() => abrir({ tipo: "nueva" })}>
            <Icono nombre="mas" />
            {t("Nueva conexión")}
          </button>
        </div>
      </header>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {aviso && <p className="mensaje mensaje--ok" role="status">{aviso}</p>}

      <section className="seccion" aria-labelledby="titulo-conexiones">
        <div className="seccion__barra">
          <h2 id="titulo-conexiones" className="seccion__titulo">
            {t("Conexiones de tu organización")}
            <span className="seccion__contador">{t("{n} activas", { n: activas })}</span>
          </h2>
        </div>
        {cargando ? (
          <p className="vacio">{t("Cargando conexiones…")}</p>
        ) : lista.length === 0 ? (
          <div className="tarjeta vacio-accion">
            <p className="vacio">{t("Todavía no hay conexiones. Crea una para que una herramienta envíe datos automáticamente.")}</p>
            <button className="boton boton--secundario" type="button" onClick={() => abrir({ tipo: "nueva" })}>
              <Icono nombre="mas" />
              {t("Nueva conexión")}
            </button>
          </div>
        ) : (
          <div className="tabla__envoltorio">
            <table className="tabla">
              <caption className="solo-lectores">{t("Conexiones con herramientas externas")}</caption>
              <thead>
                <tr>
                  <th scope="col">{t("Nombre")}</th>
                  <th scope="col">{t("Tipo")}</th>
                  <th scope="col">{t("Conexión")}</th>
                  <th scope="col">{t("Sincronización")}</th>
                  <th scope="col">{t("Creada")}</th>
                  <th scope="col">{t("Último contacto")}</th>
                  <th scope="col"><span className="solo-lectores">{t("Acciones")}</span></th>
                </tr>
              </thead>
              <tbody>
                {lista.map((c) => (
                  <tr key={c.id}>
                    <td>{c.nombre}</td>
                    <td>
                      {c.tipo === "lectura"
                        ? tj("Huella lee {servidor}", { servidor: <span className="conexiones__detalle">{c.lectura?.host}</span> })
                        : tj("Envía {llave}", { llave: <code className="conexiones__detalle">{c.prefijo}…</code> })}
                    </td>
                    <td>
                      <span className={`estado ${CONTACTO[c.estadoConexion].tono}`}>{CONTACTO[c.estadoConexion].nombre}</span>
                    </td>
                    <td><EtiquetaSincronizacion s={c.sincronizacion} /></td>
                    <td>{formatoFechaHoraCorta(c.creadoEn)}</td>
                    <td title={c.ultimoUso ? formatoFechaHoraCorta(c.ultimoUso) : undefined}>
                      {c.ultimoUso ? formatoHace(c.ultimoUso) : t("Nunca")}
                    </td>
                    <td className="tabla__acciones">
                      <button type="button" className="boton boton--chico"
                        aria-label={t("Ver el estado de {nombre}", { nombre: c.nombre })} onClick={() => abrir({ tipo: "estado", conexion: c })}>
                        {t("Ver estado")}
                      </button>
                      {c.activa && (
                        <>
                          <button type="button" className="boton boton--chico boton--secundario" disabled={sincronizando}
                            aria-label={t("Sincronizar {nombre}", { nombre: c.nombre })} onClick={() => sincronizar([c])}>
                            {t("Sincronizar")}
                          </button>
                          <button type="button" className="boton boton--chico boton--secundario"
                            aria-label={t("Renombrar {nombre}", { nombre: c.nombre })} onClick={() => abrir({ tipo: "renombrar", conexion: c })}>
                            {t("Renombrar")}
                          </button>
                          {c.tipo === "lectura" ? (
                            <button type="button" className="boton boton--chico boton--secundario"
                              aria-label={t("Editar el acceso de {nombre}", { nombre: c.nombre })} onClick={() => abrir({ tipo: "editarLectura", conexion: c })}>
                              {t("Editar acceso")}
                            </button>
                          ) : (
                            <button type="button" className="boton boton--chico boton--secundario"
                              aria-label={t("Rotar la llave de {nombre}", { nombre: c.nombre })} onClick={() => abrir({ tipo: "rotar", conexion: c })}>
                              {t("Rotar llave")}
                            </button>
                          )}
                          <button type="button" className="boton boton--chico boton--secundario boton--peligro-suave"
                            aria-label={t("Revocar {nombre}", { nombre: c.nombre })} onClick={() => abrir({ tipo: "revocar", conexion: c })}>
                            {t("Revocar")}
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
          {tj("La herramienta envía la llave en la cabecera {cabecera}. Para probarla, llama a {ping}: responde con el nombre de tu organización. Para ver la sincronización, la herramienta informa qué facturas tiene en {inventario}. Lo que llega se ve en {entregas}.", {
            cabecera: <code>Authorization: Bearer &lt;llave&gt;</code>, ping: <code>GET /entrada/ping</code>,
            inventario: <code>POST /entrada/inventario</code>, entregas: <a href="#/entregas">{t("Facturas recibidas")}</a>,
          })}
        </p>
      </section>

      <Dialogo abierto={panel.tipo !== "cerrado"} onCerrar={cerrar} titulo={titulo}
        variante={panel.tipo === "estado" || panel.tipo === "editarLectura" || (panel.tipo === "nueva" && panel.modo === "lectura")
          ? "lateral" : "centro"}
        descripcion={panel.tipo === "llave" ? t("Cópiala ahora: por seguridad no se volverá a mostrar.")
          : panel.tipo === "estado" ? t("Contacto de la herramienta y comparación entre lo que tiene la fuente y lo que recibió Huella.") : undefined}>
        {panel.tipo === "estado" && <EstadoConexion conexionId={panel.conexion.id} />}
        {panel.tipo === "nueva" && !panel.modo && (
          <div className="conexiones__tipos">
            <button type="button" className="conexiones__tipo" onClick={() => setPanel({ tipo: "nueva", modo: "envio" })}>
              <strong>{t("La herramienta envía")}</strong>
              <span>{t("Un ERP, script, Zapier, Make o n8n envía las facturas con una llave secreta. Sirve aunque la base esté dentro de la red de la empresa.")}</span>
            </button>
            <button type="button" className="conexiones__tipo" onClick={() => setPanel({ tipo: "nueva", modo: "lectura" })}>
              <strong>{t("Huella lee la base de datos")}</strong>
              <span>{t("Das un acceso de solo lectura a una base PostgreSQL publicada en internet y Huella lee las facturas sola, cada cierto tiempo. No hay que instalar nada.")}</span>
            </button>
          </div>
        )}
        {panel.tipo === "nueva" && panel.modo === "lectura" && (
          <FormLectura modo="crear" onCancelar={cerrar}
            onGuardado={(nombre) => {
              setPanel({ tipo: "cerrado" });
              setAviso(t("Conexión «{nombre}» creada. Huella hace la primera lectura en unos segundos.", { nombre }));
              cargar();
            }} />
        )}
        {panel.tipo === "editarLectura" && panel.conexion.lectura && (
          <FormLectura modo="editar" conexionId={panel.conexion.id} actual={panel.conexion.lectura} onCancelar={cerrar}
            onGuardado={() => {
              setPanel({ tipo: "cerrado" });
              setAviso(t("Acceso de «{nombre}» actualizado. Huella vuelve a leer en unos segundos.", { nombre: panel.conexion.nombre }));
              cargar();
            }} />
        )}
        {panel.tipo === "nueva" && panel.modo === "envio" && (
          <FormNombre inicial="" textoBoton={t("Crear conexión")} onCancelar={cerrar}
            guardar={async (nombre) => {
              const llave = await api.crearConexion(nombre);
              setPanel({ tipo: "llave", llave, nombre: llave.nombre ?? nombre, rotada: false });
              cargar();
            }} />
        )}
        {panel.tipo === "renombrar" && (
          <FormNombre inicial={panel.conexion.nombre} textoBoton={t("Guardar")} onCancelar={cerrar}
            guardar={async (nombre) => {
              await api.renombrarConexion(panel.conexion.id, nombre);
              setAviso(t("Nombre actualizado."));
              cerrar();
              cargar();
            }} />
        )}
        {panel.tipo === "rotar" && (
          <Confirmar
            texto={t("Se creará una llave nueva para «{nombre}» y la actual ({prefijo}…) dejará de funcionar de inmediato. Tendrás que actualizarla en la herramienta.", { nombre: panel.conexion.nombre, prefijo: panel.conexion.prefijo ?? "" })}
            textoBoton={t("Rotar llave")} onCancelar={cerrar}
            accion={async () => {
              const llave = await api.rotarConexion(panel.conexion.id);
              setPanel({ tipo: "llave", llave, nombre: panel.conexion.nombre, rotada: true });
              cargar();
            }} />
        )}
        {panel.tipo === "revocar" && (
          <Confirmar
            texto={t("«{nombre}» dejará de poder enviar datos y no se puede deshacer. Lo que ya envió se conserva.", { nombre: panel.conexion.nombre })}
            textoBoton={t("Revocar conexión")} peligro onCancelar={cerrar}
            accion={async () => {
              await api.revocarConexion(panel.conexion.id);
              setAviso(t("Se revocó la conexión «{nombre}».", { nombre: panel.conexion.nombre }));
              cerrar();
              cargar();
            }} />
        )}
        {panel.tipo === "llave" && (
          <div className="formulario">
            <p className="mensaje mensaje--aviso" role="status">
              {panel.rotada
                ? t("La llave anterior de «{nombre}» ya no funciona.", { nombre: panel.nombre })
                : t("Conexión «{nombre}» creada.", { nombre: panel.nombre })}{" "}
              {t("Guarda la llave en la herramienta: si la pierdes, rótala para obtener otra.")}
            </p>
            <Copiable etiqueta="URL" valor={panel.llave.urlBase} />
            <Copiable etiqueta={t("Llave secreta")} valor={panel.llave.llave} />
            <Copiable etiqueta={t("Prueba con curl")}
              valor={`curl -H "Authorization: Bearer ${panel.llave.llave}" ${panel.llave.urlBase}/ping`} />
            <details className="ejemplos__desplegable" open>
              <summary>{t("Cómo enviar facturas")}</summary>
              <EjemplosEnvio urlBase={panel.llave.urlBase} llave={panel.llave.llave} />
            </details>
            <div className="formulario__acciones">
              <button type="button" className="boton boton--ancho" onClick={cerrar}>{t("Ya la guardé")}</button>
            </div>
          </div>
        )}
      </Dialogo>
    </div>
    </Marco>
  );
}
