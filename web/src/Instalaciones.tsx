import { useCallback, useEffect, useState, type FormEvent } from "react";
import { api } from "./api";
import { ConfirmarEliminar } from "./componentes/ConfirmarEliminar";
import { Dialogo } from "./componentes/Dialogo";
import { Icono } from "./componentes/Icono";
import { Marco } from "./componentes/Marco";
import { Paginacion } from "./componentes/Paginacion";
import { usePaginacion } from "./componentes/usePaginacion";
import { PAISES } from "./formato";
import type { Instalacion } from "./tipos";
import { t, tj, tn } from "./i18n";

// El formulario se abre en un panel lateral; "cerrado" deja la tabla sola a todo el ancho.
type Panel = { tipo: "cerrado" } | { tipo: "nuevo" } | { tipo: "editar"; instalacion: Instalacion };

const TIPOS = ["oficina", "planta", "bodega", "flota", "tienda"];
const nombrePais = (codigo: string) => PAISES.find(([c]) => c === codigo)?.[1] ?? codigo;
const mensajeDe = (e: unknown, defecto: string) => (e instanceof Error ? e.message : defecto);

function Formulario({ instalacion, onListo, onCancelar }: {
  instalacion?: Instalacion;
  onListo: (aviso: string) => void;
  onCancelar?: () => void;
}) {
  const [nombre, setNombre] = useState(instalacion?.nombre ?? "");
  const [tipo, setTipo] = useState(instalacion?.tipo ?? "");
  const [pais, setPais] = useState(instalacion?.pais ?? "CL");
  const [region, setRegion] = useState(instalacion?.region ?? instalacion?.pais ?? "CL");
  // En una instalación nueva la región acompaña al país hasta que la persona la escribe a mano.
  const [regionManual, setRegionManual] = useState(Boolean(instalacion));
  const [error, setError] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setEnviando(true);
    const datos = { nombre, tipo: tipo.trim() || null, pais, region: region.trim() || null };
    try {
      if (instalacion) {
        const { calculosAnulados } = await api.editarInstalacion(instalacion.id, datos);
        onListo(
          calculosAnulados > 0
            ? tn(calculosAnulados,
              "Cambios guardados. Cambió la región, así que se anuló 1 cálculo de esta instalación: vuelve a calcular el período.",
              "Cambios guardados. Cambió la región, así que se anularon {n} cálculos de esta instalación: vuelve a calcular el período.")
            : t("Cambios guardados."),
        );
      } else {
        await api.crearInstalacion(datos);
        onListo(t("Instalación creada. Ya puedes usarla al agregar registros."));
      }
    } catch (err) {
      setError(mensajeDe(err, t("No se pudo guardar la instalación.")));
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
        <span>{t("Tipo (opcional)")}</span>
        <input list="tipos-instalacion" value={tipo} onChange={(e) => setTipo(e.target.value)} maxLength={50} />
        <datalist id="tipos-instalacion">
          {TIPOS.map((tipo) => (
            <option key={tipo} value={tipo} />
          ))}
        </datalist>
      </label>
      <label className="campo">
        <span>{t("País")}</span>
        <select
          value={pais}
          onChange={(e) => {
            setPais(e.target.value);
            if (!regionManual) setRegion(e.target.value);
          }}
        >
          {PAISES.map(([codigo, nombreDelPais]) => (
            <option key={codigo} value={codigo}>{nombreDelPais}</option>
          ))}
        </select>
      </label>
      <label className="campo">
        <span>{t("Región para los factores")}</span>
        <input
          value={region}
          onChange={(e) => {
            setRegion(e.target.value.toUpperCase());
            setRegionManual(true);
          }}
          maxLength={20}
        />
        <small className="ayuda">
          {t("Debe coincidir con la región de los factores de emisión (por ejemplo, CL). Si no coincide, los registros saldrán como «Sin factor aplicable».")}
          {instalacion && " " + t("Si la cambias, se anulan los cálculos de esta instalación y hay que volver a calcular.")}
        </small>
      </label>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <div className="formulario__acciones">
        <button className="boton boton--ancho" type="submit" disabled={enviando}>
          {enviando ? t("Guardando…") : instalacion ? t("Guardar cambios") : t("Crear instalación")}
        </button>
        {onCancelar && (
          <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>
            {t("Cancelar")}
          </button>
        )}
      </div>
    </form>
  );
}

export default function Instalaciones() {
  const [lista, setLista] = useState<Instalacion[]>([]);
  const paginacion = usePaginacion(lista);
  const [panel, setPanel] = useState<Panel>({ tipo: "cerrado" });
  const cerrar = () => setPanel({ tipo: "cerrado" });
  const abrir = (p: Panel) => { setAviso(null); setPanel(p); };
  const [cargando, setCargando] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);
  const [porEliminar, setPorEliminar] = useState<Instalacion | null>(null);

  const cargar = useCallback(async () => {
    try {
      setLista(await api.instalaciones());
      setError(null);
    } catch (e) {
      setError(mensajeDe(e, t("No se pudo cargar la lista de instalaciones.")));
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

  return (
    <Marco>
    <div className="pagina">
      <header className="encabezado">
        <div>
          <h1 className="cabecera__titulo">{t("Instalaciones")}</h1>
          <p className="cabecera__texto">
            {t("Sedes, plantas o flotas donde se origina la actividad. Cada registro del inventario se asocia a una instalación.")}
          </p>
        </div>
        <div className="encabezado__acciones">
          <button className="boton" type="button" onClick={() => abrir({ tipo: "nuevo" })}>
            <Icono nombre="mas" />
            {t("Nueva instalación")}
          </button>
        </div>
      </header>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {aviso && <p className="mensaje mensaje--ok" role="status">{aviso}</p>}

      <section className="seccion" aria-labelledby="titulo-lista">
          <div className="seccion__barra">
            <h2 id="titulo-lista" className="seccion__titulo">
              {t("Instalaciones de tu organización")}
              <span className="seccion__contador">{lista.length}</span>
            </h2>
          </div>
          {cargando ? (
            <p className="vacio">{t("Cargando instalaciones…")}</p>
          ) : lista.length === 0 ? (
            <div className="tarjeta vacio-accion">
              <p className="vacio">{t("Todavía no hay instalaciones. Crea la primera para empezar a registrar actividad.")}</p>
              <button className="boton boton--secundario" type="button" onClick={() => abrir({ tipo: "nuevo" })}>
                <Icono nombre="mas" />
                {t("Nueva instalación")}
              </button>
            </div>
          ) : (
            <>
            <div ref={paginacion.arriba} className="tabla__envoltorio tabla__envoltorio--paginada">
              <table className="tabla">
                <caption className="solo-lectores">{t("Instalaciones de la organización")}</caption>
                <thead>
                  <tr>
                    <th scope="col">{t("Nombre")}</th>
                    <th scope="col">{t("Tipo")}</th>
                    <th scope="col">{t("País")}</th>
                    <th scope="col">{t("Región")}</th>
                    <th scope="col"><span className="solo-lectores">{t("Acciones")}</span></th>
                  </tr>
                </thead>
                <tbody>
                  {paginacion.visibles.map((i) => (
                    <tr
                      key={i.id}
                      className={panel.tipo === "editar" && panel.instalacion.id === i.id ? "tabla__fila--editando" : undefined}
                    >
                      <td>{i.nombre}</td>
                      <td>{i.tipo ?? t("Sin tipo")}</td>
                      <td>{nombrePais(i.pais)}</td>
                      <td>{i.region ?? t("Sin región")}</td>
                      <td className="tabla__acciones">
                        <button
                          type="button"
                          className="boton boton--chico boton--secundario"
                          aria-label={t("Editar {nombre}", { nombre: i.nombre })}
                          onClick={() => abrir({ tipo: "editar", instalacion: i })}
                        >
                          {t("Editar")}
                        </button>
                        <button
                          type="button"
                          className="boton boton--chico boton--secundario boton--peligro-suave"
                          aria-label={t("Eliminar {nombre}", { nombre: i.nombre })}
                          onClick={() => { setAviso(null); setPorEliminar(i); }}
                        >
                          {t("Eliminar")}
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <Paginacion etiqueta={t("Páginas de instalaciones")} {...paginacion.props} />
            </>
          )}
          <p className="ayuda instalaciones__nota">
            {t("Solo se pueden eliminar instalaciones sin registros de actividad: los registros dependen de ellas.")}
          </p>
      </section>

      <ConfirmarEliminar
        abierto={porEliminar !== null}
        titulo={t("Eliminar instalación")}
        textoBoton={t("Eliminar instalación")}
        onCerrar={() => setPorEliminar(null)}
        eliminar={async () => {
          if (!porEliminar) return;
          await api.eliminarInstalacion(porEliminar.id);
          setPorEliminar(null);
          setAviso(t("Se eliminó la instalación «{nombre}».", { nombre: porEliminar.nombre }));
          cargar();
        }}
      >
        {porEliminar && (
          <p>
            {tj("Se eliminará {nombre} ({lugar}).", {
              nombre: <strong>{porEliminar.nombre}</strong>,
              lugar: porEliminar.region && porEliminar.region !== porEliminar.pais
                ? t("{pais}, región {region}", { pais: nombrePais(porEliminar.pais), region: porEliminar.region })
                : nombrePais(porEliminar.pais),
            })}{" "}
            {t("Si tiene registros de actividad no se podrá eliminar.")}
          </p>
        )}
      </ConfirmarEliminar>

      <Dialogo abierto={panel.tipo !== "cerrado"} onCerrar={cerrar} variante="lateral"
        titulo={panel.tipo === "editar" ? t("Editar {nombre}", { nombre: panel.instalacion.nombre }) : t("Nueva instalación")}
        descripcion={panel.tipo === "editar"
          ? t("Si cambias la región, los cálculos de sus registros en períodos abiertos se anulan y hay que volver a calcular.")
          : undefined}>
        {panel.tipo === "nuevo" && <Formulario key="nuevo" onListo={listo} onCancelar={cerrar} />}
        {panel.tipo === "editar" && (
          <Formulario key={`e-${panel.instalacion.id}`} instalacion={panel.instalacion} onListo={listo} onCancelar={cerrar} />
        )}
      </Dialogo>
    </div>
    </Marco>
  );
}
