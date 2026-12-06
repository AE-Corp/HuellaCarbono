import { useCallback, useEffect, useState } from "react";
import { api } from "../api";
import { formatoFechaHoraCorta, formatoHace } from "../formato";
import { EjemplosEnvio } from "./EjemplosEnvio";
import type { ConexionHerramienta, EstadoConexionDetalle, EstadoContacto, EstadoDocumentoFuente, SolicitudSincronizacion, TipoConexion } from "../tipos";

// Estado de una conexión: si la herramienta está en contacto y si lo que tiene la fuente coincide con lo que
// recibió Huella.

export const CONTACTO: Record<EstadoContacto, { nombre: string; tono: string }> = {
  conectada: { nombre: "Conectada", tono: "estado--ok" },
  sin_contacto: { nombre: "Sin contacto reciente", tono: "estado--aviso" },
  nunca: { nombre: "Nunca usada", tono: "" },
  revocada: { nombre: "Revocada", tono: "estado--alerta" },
  error: { nombre: "Error de lectura", tono: "estado--alerta" },
};

const DOCUMENTO: Record<EstadoDocumentoFuente, { nombre: string; tono: string; ayuda: string }> = {
  falta: { nombre: "Falta enviar", tono: "estado--alerta", ayuda: "La fuente la tiene y nunca llegó a Huella." },
  desactualizada: { nombre: "Cambió en la fuente", tono: "estado--aviso", ayuda: "Llegó, pero la fuente la modificó y no la reenvió." },
  rechazada: { nombre: "Rechazada", tono: "estado--alerta", ayuda: "Llegó y no es una factura válida: hay que corregirla en la fuente." },
  solo_en_huella: { nombre: "Solo en Huella", tono: "", ayuda: "Llegó por esta conexión, pero la fuente ya no la informa." },
};

const ENTREGA: Record<string, { nombre: string; tono: string }> = {
  recibida: { nombre: "Recibida", tono: "estado--ok" },
  sin_leer: { nombre: "Sin leer", tono: "" },
  rechazada: { nombre: "Rechazada", tono: "estado--alerta" },
};

const plural = (n: number, uno: string, varios: string) => `${n.toLocaleString("es-CL")} ${n === 1 ? uno : varios}`;

// Etiqueta de sincronización para la tabla de conexiones.
export function EtiquetaSincronizacion({ s }: { s: ConexionHerramienta["sincronizacion"] }) {
  if (!s) return <span className="estado">Sin inventario</span>;
  if (s.estado === "sincronizada")
    return <span className={s.vigente ? "estado estado--ok" : "estado estado--aviso"}>
      {s.vigente ? "Sincronizada" : "Sincronizada (antiguo)"}
    </span>;
  return <span className="estado estado--alerta">{plural(s.diferencias, "diferencia", "diferencias")}</span>;
}

const CADA_SEGUNDOS = 30;
// Mientras hay una sincronización pedida se consulta más seguido, para ver el avance casi en vivo.
const CADA_SEGUNDOS_EN_CURSO = 2;
// Si en este tiempo la herramienta no tomó la solicitud, probablemente no está corriendo.
const ESPERA_AVISO_MS = 60_000;

const abierta = (s: SolicitudSincronizacion | null | undefined) => s?.estado === "pendiente" || s?.estado === "en_curso";

function EstadoSolicitud({ s, tipo }: { s: SolicitudSincronizacion; tipo: TipoConexion }) {
  switch (s.estado) {
    case "pendiente": {
      const esperando = Date.now() - new Date(s.solicitadaEn).getTime() > ESPERA_AVISO_MS;
      return (
        <>
          <p className="estado-conexion__detalle" role="status">
            <span className="estado-conexion__girando" aria-hidden="true" />
            Solicitada {formatoHace(s.solicitadaEn)} por {s.solicitadaPor}.{" "}
            {tipo === "lectura" ? "Huella empieza a leer en unos segundos…" : "Esperando a que la herramienta la tome…"}
          </p>
          {esperando && tipo === "envio" && (
            <p className="mensaje mensaje--aviso">
              La herramienta todavía no ha consultado. Revisa que esté corriendo (en erp_demo:{" "}
              <code>herramientas/erp-demo/agente.sh</code>). La solicitud sigue en espera hasta que la tome.
            </p>
          )}
        </>
      );
    }
    case "en_curso":
      return (
        <p className="estado-conexion__detalle" role="status">
          <span className="estado-conexion__girando" aria-hidden="true" />
          {tipo === "lectura"
            ? <>Sincronizando: Huella está leyendo la base desde {formatoHace(s.tomadaEn!)}…</>
            : <>Sincronizando: la herramienta la tomó {formatoHace(s.tomadaEn!)} y está enviando lo pendiente…</>}
        </p>
      );
    case "completada":
      return (
        <p className="estado-conexion__detalle" role="status">
          <span className="estado estado--ok">Completada</span>{" "}
          {formatoHace(s.terminadaEn!)} ({formatoFechaHoraCorta(s.terminadaEn!)}), pedida por {s.solicitadaPor}.
          {s.mensaje && <span className="estado-conexion__mensaje">{s.mensaje}</span>}
        </p>
      );
    default:
      return (
        <p className="mensaje mensaje--error" role="status">
          La última sincronización {s.estado === "vencida" ? "venció" : "falló"} {formatoHace(s.terminadaEn ?? s.solicitadaEn)}.
          {s.mensaje && <> {s.mensaje}</>}
        </p>
      );
  }
}

export function EstadoConexion({ conexionId }: { conexionId: number }) {
  const [datos, setDatos] = useState<EstadoConexionDetalle | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [cargando, setCargando] = useState(false);
  const [solicitando, setSolicitando] = useState(false);
  const [reprocesando, setReprocesando] = useState(false);
  const [aviso, setAviso] = useState<string | null>(null);
  const [, setReloj] = useState(0);   // vuelve a dibujar los «hace N min»
  const enCurso = abierta(datos?.ultimaSolicitud);
  // También se consulta seguido mientras hay facturas en cola, para ver aparecer los registros.
  const rapido = enCurso || (datos?.facturas.totales.pendientes ?? 0) > 0;

  const cargar = useCallback(async () => {
    setCargando(true);
    try {
      setDatos(await api.estadoConexion(conexionId));
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo cargar el estado de la conexión.");
    } finally {
      setCargando(false);
    }
  }, [conexionId]);

  useEffect(() => {
    cargar();
  }, [cargar]);

  useEffect(() => {
    const t = setInterval(() => { cargar(); setReloj((n) => n + 1); },
      (rapido ? CADA_SEGUNDOS_EN_CURSO : CADA_SEGUNDOS) * 1000);
    return () => clearInterval(t);
  }, [cargar, rapido]);

  // Lo «por asignar» o rechazado vuelve a la cola (p. ej. después de agregar una regla o reabrir un período).
  async function reprocesar() {
    setReprocesando(true);
    setAviso(null);
    try {
      const r = await api.reprocesarFacturas();
      setAviso(r.reintentados === 0 ? "No había facturas por reprocesar." : `${r.reintentados} facturas vuelven a procesarse.`);
      await cargar();
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo reprocesar.");
    } finally {
      setReprocesando(false);
    }
  }

  async function sincronizar() {
    setSolicitando(true);
    try {
      await api.sincronizarConexion(conexionId);
      await cargar();
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo pedir la sincronización.");
    } finally {
      setSolicitando(false);
    }
  }

  if (!datos) {
    return error
      ? <p className="mensaje mensaje--error" role="alert">{error}</p>
      : <p className="vacio">Cargando estado…</p>;
  }

  const contacto = CONTACTO[datos.estadoConexion];
  const f = datos.facturas.totales;
  const s = datos.sincronizacion;
  const pendientes = s ? s.faltan + s.desactualizadas + s.rechazadas : 0;

  return (
    <div className="estado-conexion">
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}

      <section className="estado-conexion__bloque" aria-labelledby="ec-contacto">
        <h3 id="ec-contacto" className="estado-conexion__titulo">Conexión</h3>
        <p className="estado-conexion__linea">
          <span className={`estado-conexion__punto estado-conexion__punto--${datos.estadoConexion}`} aria-hidden="true" />
          <strong>{contacto.nombre}</strong>
        </p>
        {datos.tipo === "lectura" && datos.lectura ? (
          <>
            <p className="estado-conexion__detalle">
              Huella lee <code>{datos.lectura.vista}</code> en <code>{datos.lectura.host}:{datos.lectura.puerto}/{datos.lectura.baseDatos}</code>
              {" "}como <code>{datos.lectura.usuario}</code>, {datos.lectura.intervaloMinutos >= 60
                ? `cada ${datos.lectura.intervaloMinutos / 60} h` : `cada ${datos.lectura.intervaloMinutos} min`}.
            </p>
            <p className="estado-conexion__detalle">
              {datos.lectura.ultimaLecturaEn
                ? <>Última lectura correcta {formatoHace(datos.lectura.ultimaLecturaEn)} ({formatoFechaHoraCorta(datos.lectura.ultimaLecturaEn)})</>
                : "Todavía no hay una lectura correcta."}
              {datos.activa && <>{" · "}próxima {formatoFechaHoraCorta(datos.lectura.siguienteLecturaEn)}</>}
            </p>
            {datos.lectura.ultimoError
              ? <p className="mensaje mensaje--error" role="status">
                  La última lectura falló {datos.lectura.ultimoIntentoEn ? formatoHace(datos.lectura.ultimoIntentoEn) : ""}:
                  {" "}{datos.lectura.ultimoError} Corrige el acceso en «Editar acceso» o en la base del cliente.
                </p>
              : datos.lectura.ultimoResultado && <p className="estado-conexion__detalle">Resultado: {datos.lectura.ultimoResultado}</p>}
          </>
        ) : (
          <p className="estado-conexion__detalle">
            {datos.ultimoUso
              ? <>Último contacto {formatoHace(datos.ultimoUso)} ({formatoFechaHoraCorta(datos.ultimoUso)})</>
              : "La herramienta todavía no ha usado la llave."}
            {" · "}llave <code>{datos.prefijo}…</code>
          </p>
        )}
        {datos.tipo === "envio" && datos.activa && (
          <details className="ejemplos__desplegable" open={datos.estadoConexion === "nunca"}>
            <summary>Cómo enviar facturas</summary>
            <EjemplosEnvio urlBase={datos.urlBase} />
          </details>
        )}
        {datos.estadoConexion === "sin_contacto" && (
          <p className="mensaje mensaje--aviso">
            Hace más de un día que la herramienta no se comunica. Revisa que siga funcionando y que use la llave actual.
          </p>
        )}
      </section>

      <section className="estado-conexion__bloque" aria-labelledby="ec-sinc">
        <div className="estado-conexion__cabecera">
          <h3 id="ec-sinc" className="estado-conexion__titulo">Sincronización con la fuente</h3>
          {datos.activa && (
            <button type="button" className="boton boton--chico" onClick={sincronizar} disabled={solicitando || enCurso}>
              {enCurso ? "Sincronizando…" : solicitando ? "Pidiendo…" : "Sincronizar ahora"}
            </button>
          )}
        </div>
        {datos.ultimaSolicitud && <EstadoSolicitud s={datos.ultimaSolicitud} tipo={datos.tipo} />}
        {!s ? (
          <>
            <p className="estado-conexion__linea"><strong>Sin inventario</strong></p>
            {datos.tipo === "lectura" ? (
              <p className="estado-conexion__detalle">Aparece después de la primera lectura correcta de la base.</p>
            ) : (<>
            <p className="estado-conexion__detalle">
              Para comparar, la herramienta debe informar qué facturas tiene (clave y SHA-256 de cada archivo) en{" "}
              <code>POST /entrada/inventario</code>, por ejemplo al terminar cada envío:
            </p>
            <pre className="estado-conexion__codigo"><code>{`curl -H "Authorization: Bearer <llave>" -H "Content-Type: application/json" \\
  -d '{"documentos":[{"clave":"76111111-6/33/1001","hash":"<sha256>"}]}' \\
  <url>/entrada/inventario`}</code></pre>
            </>)}
          </>
        ) : (
          <>
            <p className="estado-conexion__linea">
              <span className={`estado-conexion__punto estado-conexion__punto--${pendientes === 0 ? "conectada" : "revocada"}`} aria-hidden="true" />
              <strong>{pendientes === 0 ? "Sincronizada" : `${plural(pendientes, "factura", "facturas")} por resolver`}</strong>
            </p>
            <div className="estado-conexion__barra" role="img"
              aria-label={`${s.alDia} de ${s.enFuente} documentos de la fuente al día en Huella`}>
              <span style={{ width: `${s.enFuente === 0 ? 100 : (s.alDia / s.enFuente) * 100}%` }} />
            </div>
            <p className="estado-conexion__detalle">
              {s.alDia.toLocaleString("es-CL")} de {plural(s.enFuente, "documento", "documentos")} de la fuente al día en Huella.
              {" "}Inventario informado {formatoHace(s.informadoEn)}.
            </p>
            {!s.vigente && (
              <p className="mensaje mensaje--aviso">
                El inventario tiene más de un día: la comparación puede no reflejar lo que hay hoy en la fuente.
              </p>
            )}
            <dl className="estado-conexion__cifras">
              <div><dt>En la fuente</dt><dd>{s.enFuente.toLocaleString("es-CL")}</dd></div>
              <div><dt>Al día</dt><dd>{s.alDia.toLocaleString("es-CL")}</dd></div>
              <div><dt>Faltan enviar</dt><dd className={s.faltan ? "estado-conexion__alerta" : ""}>{s.faltan}</dd></div>
              <div><dt>Cambiaron en la fuente</dt><dd className={s.desactualizadas ? "estado-conexion__alerta" : ""}>{s.desactualizadas}</dd></div>
              <div><dt>Rechazadas</dt><dd className={s.rechazadas ? "estado-conexion__alerta" : ""}>{s.rechazadas}</dd></div>
              <div><dt>Solo en Huella</dt><dd>{s.soloEnHuella}</dd></div>
            </dl>

            {s.diferencias.length > 0 && (
              <div className="tabla__envoltorio">
                <table className="tabla tabla--compacta">
                  <caption className="solo-lectores">Diferencias entre la fuente y Huella</caption>
                  <thead>
                    <tr><th scope="col">Documento</th><th scope="col">Situación</th><th scope="col">Entrega</th></tr>
                  </thead>
                  <tbody>
                    {s.diferencias.map((d) => (
                      <tr key={`${d.estado}-${d.clave}`}>
                        <td><code>{d.clave}</code></td>
                        <td><span className={`estado ${DOCUMENTO[d.estado].tono}`} title={DOCUMENTO[d.estado].ayuda}>
                          {DOCUMENTO[d.estado].nombre}
                        </span></td>
                        <td>{d.entregaId ? `N.º ${d.entregaId}` : "—"}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
            {s.diferenciasTruncadas && <p className="ayuda">Se muestran las primeras {s.diferencias.length} diferencias.</p>}
          </>
        )}
      </section>

      <section className="estado-conexion__bloque" aria-labelledby="ec-registros">
        <div className="estado-conexion__cabecera">
          <h3 id="ec-registros" className="estado-conexion__titulo">Registros creados</h3>
          {(f.porAsignar > 0 || f.rechazadas > 0) && (
            <button type="button" className="boton boton--chico boton--secundario" onClick={reprocesar} disabled={reprocesando}>
              {reprocesando ? "Reprocesando…" : "Reprocesar"}
            </button>
          )}
        </div>
        <p className="estado-conexion__detalle">
          Cada factura recibida se convierte en registros del inventario según las{" "}
          <a href="#/reglas">reglas de facturas</a>, y queda en el historial con esta conexión como autora.
        </p>
        <dl className="estado-conexion__cifras">
          <div><dt>Registros</dt><dd>{f.registros.toLocaleString("es-CL")}</dd></div>
          <div><dt>Facturas procesadas</dt><dd>{f.procesadas.toLocaleString("es-CL")}</dd></div>
          <div><dt>En cola</dt><dd>{f.pendientes.toLocaleString("es-CL")}</dd></div>
          <div><dt>Por asignar</dt><dd className={f.porAsignar ? "estado-conexion__alerta" : ""}>{f.porAsignar}</dd></div>
          <div><dt>Rechazadas</dt><dd className={f.rechazadas ? "estado-conexion__alerta" : ""}>{f.rechazadas}</dd></div>
        </dl>
        {datos.facturas.problemas.length > 0 && (
          <ul className="estado-conexion__problemas">
            {datos.facturas.problemas.map((p) => (
              <li key={`${p.entregaId}-${p.clave}`}>
                <div>
                  <code>{p.clave}</code>{" "}
                  <span className={`estado ${p.estado === "rechazado" ? "estado--alerta" : "estado--aviso"}`}>
                    {p.estado === "rechazado" ? "Rechazada" : "Por asignar"}
                  </span>
                </div>
                {p.motivos.map((m, i) => <p key={i} className="estado-conexion__detalle">{m.mensaje}</p>)}
              </li>
            ))}
          </ul>
        )}
        {(f.porAsignar > 0 || f.rechazadas > 0) && (
          <p className="estado-conexion__detalle">
            <a href={`#/entregas?conexion=${datos.id}&estado=por_resolver`}>Resolver en «Facturas recibidas»</a>:
            muestra qué regla falta y la crea con los datos de la factura.
          </p>
        )}
        {aviso && <p className="mensaje mensaje--ok" role="status">{aviso}</p>}
      </section>

      <section className="estado-conexion__bloque" aria-labelledby="ec-entregas">
        <div className="estado-conexion__cabecera">
          <h3 id="ec-entregas" className="estado-conexion__titulo">Entregas recibidas</h3>
          {datos.entregas.total > 0 && <a href={`#/entregas?conexion=${datos.id}`}>Ver todas</a>}
        </div>
        <p className="estado-conexion__detalle">
          {plural(datos.entregas.total, "entrega", "entregas")} con {plural(datos.entregas.documentos, "documento", "documentos")}
          {" · "}{datos.entregas.recibidas} recibidas · {datos.entregas.sinLeer} sin leer · {datos.entregas.rechazadas} rechazadas
        </p>
        {datos.ultimasEntregas.length === 0 ? (
          <p className="vacio">Todavía no llega ningún archivo por esta conexión.</p>
        ) : (
          <ul className="estado-conexion__entregas">
            {datos.ultimasEntregas.map((e) => (
              <li key={e.id}>
                <span className="estado-conexion__archivo">N.º {e.id} · {e.archivo}</span>
                <span className={`estado ${ENTREGA[e.estado]?.tono ?? ""}`}>{ENTREGA[e.estado]?.nombre ?? e.estado}</span>
                <time dateTime={e.recibidaEn}>{formatoFechaHoraCorta(e.recibidaEn)}</time>
              </li>
            ))}
          </ul>
        )}
      </section>

      <div className="formulario__acciones">
        <button type="button" className="boton boton--secundario" onClick={cargar} disabled={cargando}>
          {cargando ? "Actualizando…" : "Actualizar"}
        </button>
        <span className="ayuda">Se actualiza solo cada {rapido ? CADA_SEGUNDOS_EN_CURSO : CADA_SEGUNDOS} s.</span>
      </div>
    </div>
  );
}
