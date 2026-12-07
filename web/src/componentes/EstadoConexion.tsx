import { useCallback, useEffect, useState } from "react";
import { api } from "../api";
import { formatoFechaHoraCorta, formatoHace } from "../formato";
import { EjemplosEnvio } from "./EjemplosEnvio";
import type { ConexionHerramienta, EstadoConexionDetalle, EstadoContacto, EstadoDocumentoFuente, SolicitudSincronizacion, TipoConexion } from "../tipos";
import { LOCALE, t, tj, tn } from "../i18n";

// Estado de una conexión: si la herramienta está en contacto y si lo que tiene la fuente coincide con lo que
// recibió Huella.

export const CONTACTO: Record<EstadoContacto, { nombre: string; tono: string }> = {
  conectada: { nombre: t("Conectada"), tono: "estado--ok" },
  sin_contacto: { nombre: t("Sin contacto reciente"), tono: "estado--aviso" },
  nunca: { nombre: t("Nunca usada"), tono: "" },
  revocada: { nombre: t("Revocada"), tono: "estado--alerta" },
  error: { nombre: t("Error de lectura"), tono: "estado--alerta" },
};

const DOCUMENTO: Record<EstadoDocumentoFuente, { nombre: string; tono: string; ayuda: string }> = {
  falta: { nombre: t("Falta enviar"), tono: "estado--alerta", ayuda: t("La fuente la tiene y nunca llegó a Huella.") },
  desactualizada: { nombre: t("Cambió en la fuente"), tono: "estado--aviso", ayuda: t("Llegó, pero la fuente la modificó y no la reenvió.") },
  rechazada: { nombre: t("Rechazada"), tono: "estado--alerta", ayuda: t("Llegó y no es una factura válida: hay que corregirla en la fuente.") },
  solo_en_huella: { nombre: t("Solo en Huella"), tono: "", ayuda: t("Llegó por esta conexión, pero la fuente ya no la informa.") },
};

const ENTREGA: Record<string, { nombre: string; tono: string }> = {
  recibida: { nombre: t("Recibida"), tono: "estado--ok" },
  sin_leer: { nombre: t("Sin leer"), tono: "" },
  rechazada: { nombre: t("Rechazada"), tono: "estado--alerta" },
};

// Cantidad con su palabra: "{n} factura" / "{n} facturas", con el número formateado.
// revisar-textos: ignorar (las claves llegan de quien llama a plural())
const plural = (n: number, uno: string, varios: string) => tn(n, uno, varios, { n: n.toLocaleString(LOCALE) });

// Etiqueta de sincronización para la tabla de conexiones.
export function EtiquetaSincronizacion({ s }: { s: ConexionHerramienta["sincronizacion"] }) {
  if (!s) return <span className="estado">{t("Sin inventario")}</span>;
  if (s.estado === "sincronizada")
    return <span className={s.vigente ? "estado estado--ok" : "estado estado--aviso"}>
      {s.vigente ? t("Sincronizada") : t("Sincronizada (antiguo)")}
    </span>;
  return <span className="estado estado--alerta">{plural(s.diferencias, "{n} diferencia", "{n} diferencias")}</span>;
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
            {t("Solicitada {hace} por {persona}.", { hace: formatoHace(s.solicitadaEn), persona: s.solicitadaPor })}{" "}
            {tipo === "lectura" ? t("Huella empieza a leer en unos segundos…") : t("Esperando a que la herramienta la tome…")}
          </p>
          {esperando && tipo === "envio" && (
            <p className="mensaje mensaje--aviso">
              {tj("La herramienta todavía no ha consultado. Revisa que esté corriendo (en erp_demo: {script}). La solicitud sigue en espera hasta que la tome.", {
                script: <code>herramientas/erp-demo/agente.sh</code>,
              })}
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
            ? t("Sincronizando: Huella está leyendo la base desde {hace}…", { hace: formatoHace(s.tomadaEn!) })
            : t("Sincronizando: la herramienta la tomó {hace} y está enviando lo pendiente…", { hace: formatoHace(s.tomadaEn!) })}
        </p>
      );
    case "completada":
      return (
        <p className="estado-conexion__detalle" role="status">
          <span className="estado estado--ok">{t("Completada")}</span>{" "}
          {t("{hace} ({fecha}), pedida por {persona}.", { hace: formatoHace(s.terminadaEn!), fecha: formatoFechaHoraCorta(s.terminadaEn!), persona: s.solicitadaPor })}
          {s.mensaje && <span className="estado-conexion__mensaje">{s.mensaje}</span>}
        </p>
      );
    default:
      return (
        <p className="mensaje mensaje--error" role="status">
          {s.estado === "vencida"
            ? t("La última sincronización venció {hace}.", { hace: formatoHace(s.terminadaEn ?? s.solicitadaEn) })
            : t("La última sincronización falló {hace}.", { hace: formatoHace(s.terminadaEn ?? s.solicitadaEn) })}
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
      setError(e instanceof Error ? e.message : t("No se pudo cargar el estado de la conexión."));
    } finally {
      setCargando(false);
    }
  }, [conexionId]);

  useEffect(() => {
    cargar();
  }, [cargar]);

  useEffect(() => {
    const reloj = setInterval(() => { cargar(); setReloj((n) => n + 1); },
      (rapido ? CADA_SEGUNDOS_EN_CURSO : CADA_SEGUNDOS) * 1000);
    return () => clearInterval(reloj);
  }, [cargar, rapido]);

  // Lo «por asignar» o rechazado vuelve a la cola (p. ej. después de agregar una regla o reabrir un período).
  async function reprocesar() {
    setReprocesando(true);
    setAviso(null);
    try {
      const r = await api.reprocesarFacturas();
      setAviso(r.reintentados === 0 ? t("No había facturas por reprocesar.") : tn(r.reintentados, "1 factura vuelve a procesarse.", "{n} facturas vuelven a procesarse."));
      await cargar();
    } catch (e) {
      setError(e instanceof Error ? e.message : t("No se pudo reprocesar."));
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
      setError(e instanceof Error ? e.message : t("No se pudo pedir la sincronización."));
    } finally {
      setSolicitando(false);
    }
  }

  if (!datos) {
    return error
      ? <p className="mensaje mensaje--error" role="alert">{error}</p>
      : <p className="vacio">{t("Cargando estado…")}</p>;
  }

  const contacto = CONTACTO[datos.estadoConexion];
  const f = datos.facturas.totales;
  const s = datos.sincronizacion;
  const pendientes = s ? s.faltan + s.desactualizadas + s.rechazadas : 0;

  return (
    <div className="estado-conexion">
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}

      <section className="estado-conexion__bloque" aria-labelledby="ec-contacto">
        <h3 id="ec-contacto" className="estado-conexion__titulo">{t("Conexión")}</h3>
        <p className="estado-conexion__linea">
          <span className={`estado-conexion__punto estado-conexion__punto--${datos.estadoConexion}`} aria-hidden="true" />
          <strong>{contacto.nombre}</strong>
        </p>
        {datos.tipo === "lectura" && datos.lectura ? (
          <>
            <p className="estado-conexion__detalle">
              {tj("Huella lee {vista} en {servidor} como {usuario}, {intervalo}.", {
                vista: <code>{datos.lectura.vista}</code>,
                servidor: <code>{datos.lectura.host}:{datos.lectura.puerto}/{datos.lectura.baseDatos}</code>,
                usuario: <code>{datos.lectura.usuario}</code>,
                intervalo: datos.lectura.intervaloMinutos >= 60
                  ? t("cada {n} h", { n: datos.lectura.intervaloMinutos / 60 }) : t("cada {n} min", { n: datos.lectura.intervaloMinutos }),
              })}
            </p>
            <p className="estado-conexion__detalle">
              {datos.lectura.ultimaLecturaEn
                ? t("Última lectura correcta {hace} ({fecha})", { hace: formatoHace(datos.lectura.ultimaLecturaEn), fecha: formatoFechaHoraCorta(datos.lectura.ultimaLecturaEn) })
                : t("Todavía no hay una lectura correcta.")}
              {datos.activa && <>{" · "}{t("próxima {fecha}", { fecha: formatoFechaHoraCorta(datos.lectura.siguienteLecturaEn) })}</>}
            </p>
            {datos.lectura.ultimoError
              ? <p className="mensaje mensaje--error" role="status">
                  {t("La última lectura falló {hace}:", { hace: datos.lectura.ultimoIntentoEn ? formatoHace(datos.lectura.ultimoIntentoEn) : "" })}
                  {" "}{datos.lectura.ultimoError} {t("Corrige el acceso en «Editar acceso» o en la base del cliente.")}
                </p>
              : datos.lectura.ultimoResultado && <p className="estado-conexion__detalle">{t("Resultado: {resultado}", { resultado: datos.lectura.ultimoResultado })}</p>}
          </>
        ) : (
          <p className="estado-conexion__detalle">
            {datos.ultimoUso
              ? t("Último contacto {hace} ({fecha})", { hace: formatoHace(datos.ultimoUso), fecha: formatoFechaHoraCorta(datos.ultimoUso) })
              : t("La herramienta todavía no ha usado la llave.")}
            {" · "}{tj("llave {prefijo}", { prefijo: <code>{datos.prefijo}…</code> })}
          </p>
        )}
        {datos.tipo === "envio" && datos.activa && (
          <details className="ejemplos__desplegable" open={datos.estadoConexion === "nunca"}>
            <summary>{t("Cómo enviar facturas")}</summary>
            <EjemplosEnvio urlBase={datos.urlBase} />
          </details>
        )}
        {datos.estadoConexion === "sin_contacto" && (
          <p className="mensaje mensaje--aviso">
            {t("Hace más de un día que la herramienta no se comunica. Revisa que siga funcionando y que use la llave actual.")}
          </p>
        )}
      </section>

      <section className="estado-conexion__bloque" aria-labelledby="ec-sinc">
        <div className="estado-conexion__cabecera">
          <h3 id="ec-sinc" className="estado-conexion__titulo">{t("Sincronización con la fuente")}</h3>
          {datos.activa && (
            <button type="button" className="boton boton--chico" onClick={sincronizar} disabled={solicitando || enCurso}>
              {enCurso ? t("Sincronizando…") : solicitando ? t("Pidiendo…") : t("Sincronizar ahora")}
            </button>
          )}
        </div>
        {datos.ultimaSolicitud && <EstadoSolicitud s={datos.ultimaSolicitud} tipo={datos.tipo} />}
        {!s ? (
          <>
            <p className="estado-conexion__linea"><strong>{t("Sin inventario")}</strong></p>
            {datos.tipo === "lectura" ? (
              <p className="estado-conexion__detalle">{t("Aparece después de la primera lectura correcta de la base.")}</p>
            ) : (<>
            <p className="estado-conexion__detalle">
              {tj("Para comparar, la herramienta debe informar qué facturas tiene (clave y SHA-256 de cada archivo) en {ruta}, por ejemplo al terminar cada envío:", {
                ruta: <code>POST /entrada/inventario</code>,
              })}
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
              <strong>{pendientes === 0 ? t("Sincronizada") : plural(pendientes, "{n} factura por resolver", "{n} facturas por resolver")}</strong>
            </p>
            <div className="estado-conexion__barra" role="img"
              aria-label={t("{alDia} de {total} documentos de la fuente al día en Huella", { alDia: s.alDia, total: s.enFuente })}>
              <span style={{ width: `${s.enFuente === 0 ? 100 : (s.alDia / s.enFuente) * 100}%` }} />
            </div>
            <p className="estado-conexion__detalle">
              {tn(s.enFuente, "{alDia} de {n} documento de la fuente al día en Huella.", "{alDia} de {n} documentos de la fuente al día en Huella.", {
                alDia: s.alDia.toLocaleString(LOCALE), n: s.enFuente.toLocaleString(LOCALE),
              })}
              {" "}{t("Inventario informado {hace}.", { hace: formatoHace(s.informadoEn) })}
            </p>
            {!s.vigente && (
              <p className="mensaje mensaje--aviso">
                {t("El inventario tiene más de un día: la comparación puede no reflejar lo que hay hoy en la fuente.")}
              </p>
            )}
            <dl className="estado-conexion__cifras">
              <div><dt>{t("En la fuente")}</dt><dd>{s.enFuente.toLocaleString(LOCALE)}</dd></div>
              <div><dt>{t("Al día")}</dt><dd>{s.alDia.toLocaleString(LOCALE)}</dd></div>
              <div><dt>{t("Faltan enviar")}</dt><dd className={s.faltan ? "estado-conexion__alerta" : ""}>{s.faltan}</dd></div>
              <div><dt>{t("Cambiaron en la fuente")}</dt><dd className={s.desactualizadas ? "estado-conexion__alerta" : ""}>{s.desactualizadas}</dd></div>
              <div><dt>{t("Rechazadas")}</dt><dd className={s.rechazadas ? "estado-conexion__alerta" : ""}>{s.rechazadas}</dd></div>
              <div><dt>{t("Solo en Huella")}</dt><dd>{s.soloEnHuella}</dd></div>
            </dl>

            {s.diferencias.length > 0 && (
              <div className="tabla__envoltorio">
                <table className="tabla tabla--compacta">
                  <caption className="solo-lectores">{t("Diferencias entre la fuente y Huella")}</caption>
                  <thead>
                    <tr><th scope="col">{t("Documento")}</th><th scope="col">{t("Situación")}</th><th scope="col">{t("Entrega")}</th></tr>
                  </thead>
                  <tbody>
                    {s.diferencias.map((d) => (
                      <tr key={`${d.estado}-${d.clave}`}>
                        <td><code>{d.clave}</code></td>
                        <td><span className={`estado ${DOCUMENTO[d.estado].tono}`} title={DOCUMENTO[d.estado].ayuda}>
                          {DOCUMENTO[d.estado].nombre}
                        </span></td>
                        <td>{d.entregaId ? t("N.º {n}", { n: d.entregaId }) : "—"}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
            {s.diferenciasTruncadas && <p className="ayuda">{t("Se muestran las primeras {n} diferencias.", { n: s.diferencias.length })}</p>}
          </>
        )}
      </section>

      <section className="estado-conexion__bloque" aria-labelledby="ec-registros">
        <div className="estado-conexion__cabecera">
          <h3 id="ec-registros" className="estado-conexion__titulo">{t("Registros creados")}</h3>
          {(f.porAsignar > 0 || f.rechazadas > 0) && (
            <button type="button" className="boton boton--chico boton--secundario" onClick={reprocesar} disabled={reprocesando}>
              {reprocesando ? t("Reprocesando…") : t("Reprocesar")}
            </button>
          )}
        </div>
        <p className="estado-conexion__detalle">
          {tj("Cada factura recibida se convierte en registros del inventario según las {reglas}, y queda en el historial con esta conexión como autora.", {
            reglas: <a href="#/reglas">{t("reglas de facturas")}</a>,
          })}
        </p>
        <dl className="estado-conexion__cifras">
          <div><dt>{t("Registros")}</dt><dd>{f.registros.toLocaleString(LOCALE)}</dd></div>
          <div><dt>{t("Facturas procesadas")}</dt><dd>{f.procesadas.toLocaleString(LOCALE)}</dd></div>
          <div><dt>{t("En cola")}</dt><dd>{f.pendientes.toLocaleString(LOCALE)}</dd></div>
          <div><dt>{t("Por asignar")}</dt><dd className={f.porAsignar ? "estado-conexion__alerta" : ""}>{f.porAsignar}</dd></div>
          <div><dt>{t("Rechazadas")}</dt><dd className={f.rechazadas ? "estado-conexion__alerta" : ""}>{f.rechazadas}</dd></div>
        </dl>
        {datos.facturas.problemas.length > 0 && (
          <ul className="estado-conexion__problemas">
            {datos.facturas.problemas.map((p) => (
              <li key={`${p.entregaId}-${p.clave}`}>
                <div>
                  <code>{p.clave}</code>{" "}
                  <span className={`estado ${p.estado === "rechazado" ? "estado--alerta" : "estado--aviso"}`}>
                    {p.estado === "rechazado" ? t("Rechazada") : t("Por asignar")}
                  </span>
                </div>
                {p.motivos.map((m, i) => <p key={i} className="estado-conexion__detalle">{m.mensaje}</p>)}
              </li>
            ))}
          </ul>
        )}
        {(f.porAsignar > 0 || f.rechazadas > 0) && (
          <p className="estado-conexion__detalle">
            <a href={`#/entregas?conexion=${datos.id}&estado=por_resolver`}>{t("Resolver en «Facturas recibidas»")}</a>:
            {" "}{t("muestra qué regla falta y la crea con los datos de la factura.")}
          </p>
        )}
        {aviso && <p className="mensaje mensaje--ok" role="status">{aviso}</p>}
      </section>

      <section className="estado-conexion__bloque" aria-labelledby="ec-entregas">
        <div className="estado-conexion__cabecera">
          <h3 id="ec-entregas" className="estado-conexion__titulo">{t("Entregas recibidas")}</h3>
          {datos.entregas.total > 0 && <a href={`#/entregas?conexion=${datos.id}`}>{t("Ver todas")}</a>}
        </div>
        <p className="estado-conexion__detalle">
          {plural(datos.entregas.total, "{n} entrega", "{n} entregas")} {t("con")} {plural(datos.entregas.documentos, "{n} documento", "{n} documentos")}
          {" · "}{t("{n} recibidas", { n: datos.entregas.recibidas })} · {t("{n} sin leer", { n: datos.entregas.sinLeer })} · {t("{n} rechazadas", { n: datos.entregas.rechazadas })}
        </p>
        {datos.ultimasEntregas.length === 0 ? (
          <p className="vacio">{t("Todavía no llega ningún archivo por esta conexión.")}</p>
        ) : (
          <ul className="estado-conexion__entregas">
            {datos.ultimasEntregas.map((e) => (
              <li key={e.id}>
                <span className="estado-conexion__archivo">{t("N.º {n}", { n: e.id })} · {e.archivo}</span>
                <span className={`estado ${ENTREGA[e.estado]?.tono ?? ""}`}>{ENTREGA[e.estado]?.nombre ?? e.estado}</span>
                <time dateTime={e.recibidaEn}>{formatoFechaHoraCorta(e.recibidaEn)}</time>
              </li>
            ))}
          </ul>
        )}
      </section>

      <div className="formulario__acciones">
        <button type="button" className="boton boton--secundario" onClick={cargar} disabled={cargando}>
          {cargando ? t("Actualizando…") : t("Actualizar")}
        </button>
        <span className="ayuda">{t("Se actualiza solo cada {n} s.", { n: rapido ? CADA_SEGUNDOS_EN_CURSO : CADA_SEGUNDOS })}</span>
      </div>
    </div>
  );
}
