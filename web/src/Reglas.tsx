import { useCallback, useEffect, useState } from "react";
import { api } from "./api";
import { ConfirmarEliminar } from "./componentes/ConfirmarEliminar";
import { Dialogo } from "./componentes/Dialogo";
import { CAMPOS, FormInstalacion, FormProveedor } from "./componentes/FormulariosRegla";
import { Icono } from "./componentes/Icono";
import { Marco } from "./componentes/Marco";
import { ProbarFactura } from "./componentes/ProbarFactura";
import type {
  Categoria, DatosReglaInstalacion, DatosReglaProveedor, Instalacion, ReglaInstalacion,
  ReglaProveedor, Reglas as ListaReglas,
} from "./tipos";
import { t } from "./i18n";

// Reglas para convertir facturas electrónicas en registros de actividad.
const mensajeDe = (e: unknown, defecto: string) => (e instanceof Error ? e.message : defecto);

type Panel =
  | { tipo: "cerrado" }
  | { tipo: "proveedor"; regla?: ReglaProveedor; inicial?: Partial<DatosReglaProveedor> }
  | { tipo: "instalacion"; regla?: ReglaInstalacion; inicial?: Partial<DatosReglaInstalacion> };

type PorEliminar = { tipo: "proveedor"; regla: ReglaProveedor } | { tipo: "instalacion"; regla: ReglaInstalacion };

export default function Reglas() {
  const [reglas, setReglas] = useState<ListaReglas>({ proveedores: [], instalaciones: [] });
  const [categorias, setCategorias] = useState<Categoria[]>([]);
  const [instalaciones, setInstalaciones] = useState<Instalacion[]>([]);
  const [cargando, setCargando] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);
  const [panel, setPanel] = useState<Panel>({ tipo: "cerrado" });
  const [porEliminar, setPorEliminar] = useState<PorEliminar | null>(null);
  const [version, setVersion] = useState(0);
  const cerrar = () => setPanel({ tipo: "cerrado" });
  const abrir = (p: Panel) => { setAviso(null); setPanel(p); };

  const cargar = useCallback(async () => {
    try {
      const [r, c, i] = await Promise.all([api.reglas(), api.categorias(), api.instalaciones()]);
      setReglas(r);
      setCategorias(c);
      setInstalaciones(i);
      setError(null);
    } catch (e) {
      setError(mensajeDe(e, t("No se pudieron cargar las reglas.")));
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
    setVersion((v) => v + 1);
  };

  return (
    <Marco>
    <div className="pagina">
      <header className="encabezado">
        <div>
          <h1 className="cabecera__titulo">{t("Reglas de facturas")}</h1>
          <p className="cabecera__texto">
            {t("Indican cómo convertir las facturas electrónicas de cada proveedor en registros de actividad: qué categoría son, qué ítem trae el consumo y a qué instalación corresponden. Si falta una regla, la factura queda por asignar.")}
          </p>
        </div>
      </header>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {aviso && <p className="mensaje mensaje--ok" role="status">{aviso}</p>}

      <section className="seccion" aria-labelledby="titulo-probar">
        <div className="seccion__barra">
          <h2 id="titulo-probar" className="seccion__titulo">{t("Probar con una factura")}</h2>
        </div>
        <ProbarFactura recargar={version}
          crearReglaProveedor={(inicial) => abrir({ tipo: "proveedor", inicial })}
          crearReglaInstalacion={(inicial) => abrir({ tipo: "instalacion", inicial })} />
      </section>

      <section className="seccion" aria-labelledby="titulo-proveedores">
        <div className="seccion__barra">
          <h2 id="titulo-proveedores" className="seccion__titulo">
            {t("Proveedores")}
            <span className="seccion__contador">{reglas.proveedores.length}</span>
          </h2>
          <button className="boton boton--secundario" type="button" onClick={() => abrir({ tipo: "proveedor" })}>
            <Icono nombre="mas" />
            {t("Nueva regla de proveedor")}
          </button>
        </div>
        {cargando ? <p className="vacio">{t("Cargando reglas…")}</p> : reglas.proveedores.length === 0 ? (
          <p className="vacio">{t("Todavía no hay reglas de proveedor. Prueba una factura arriba para crear la primera con sus datos.")}</p>
        ) : (
          <div className="tabla__envoltorio">
            <table className="tabla">
              <caption className="solo-lectores">{t("Reglas de proveedor")}</caption>
              <thead>
                <tr>
                  <th scope="col">{t("Proveedor")}</th>
                  <th scope="col">{t("Ítem contiene")}</th>
                  <th scope="col">{t("Categoría")}</th>
                  <th scope="col">{t("Unidad")}</th>
                  <th scope="col">{t("Instalación por defecto")}</th>
                  <th scope="col"><span className="solo-lectores">{t("Acciones")}</span></th>
                </tr>
              </thead>
              <tbody>
                {reglas.proveedores.map((r) => (
                  <tr key={r.id}>
                    <td>{r.nombre ?? r.rutEmisor}{r.nombre && <small className="ayuda"> · {r.rutEmisor}</small>}</td>
                    <td>{r.itemContiene || <span className="ayuda">{t("Cualquier ítem")}</span>}</td>
                    <td>{r.categoria}</td>
                    <td>{r.unidad ?? <span className="ayuda">{t("La del ítem")}</span>}</td>
                    <td>{r.instalacion ?? <span className="ayuda">{t("Según reglas")}</span>}</td>
                    <td className="tabla__acciones">
                      <button type="button" className="boton boton--chico boton--secundario"
                        aria-label={t("Editar regla de {proveedor}", { proveedor: r.nombre ?? r.rutEmisor })} onClick={() => abrir({ tipo: "proveedor", regla: r })}>
                        {t("Editar")}
                      </button>
                      <button type="button" className="boton boton--chico boton--secundario boton--peligro-suave"
                        aria-label={t("Eliminar regla de {proveedor}", { proveedor: r.nombre ?? r.rutEmisor })}
                        onClick={() => { setAviso(null); setPorEliminar({ tipo: "proveedor", regla: r }); }}>
                        {t("Eliminar")}
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section className="seccion" aria-labelledby="titulo-instalaciones">
        <div className="seccion__barra">
          <h2 id="titulo-instalaciones" className="seccion__titulo">
            {t("Instalaciones")}
            <span className="seccion__contador">{reglas.instalaciones.length}</span>
          </h2>
          <button className="boton boton--secundario" type="button" onClick={() => abrir({ tipo: "instalacion" })}>
            <Icono nombre="mas" />
            {t("Nueva regla de instalación")}
          </button>
        </div>
        {!cargando && reglas.instalaciones.length === 0 ? (
          <p className="vacio">
            {instalaciones.length === 1
              ? t("Sin reglas de instalación se usa la instalación por defecto del proveedor o, como hay una sola, «{nombre}».", { nombre: instalaciones[0].nombre })
              : t("Sin reglas de instalación se usa la instalación por defecto del proveedor.")}
          </p>
        ) : !cargando && (
          <div className="tabla__envoltorio">
            <table className="tabla">
              <caption className="solo-lectores">{t("Reglas de instalación")}</caption>
              <thead>
                <tr>
                  <th scope="col">{t("Se reconoce por")}</th>
                  <th scope="col">{t("Valor")}</th>
                  <th scope="col">{t("Proveedor")}</th>
                  <th scope="col">{t("Instalación")}</th>
                  <th scope="col"><span className="solo-lectores">{t("Acciones")}</span></th>
                </tr>
              </thead>
              <tbody>
                {reglas.instalaciones.map((r) => (
                  <tr key={r.id}>
                    <td>{CAMPOS[r.campo].nombre}</td>
                    <td><code>{r.valor}</code></td>
                    <td>{r.rutEmisor ? (r.proveedor ?? r.rutEmisor) : <span className="ayuda">{t("Cualquiera")}</span>}</td>
                    <td>{r.instalacion}</td>
                    <td className="tabla__acciones">
                      <button type="button" className="boton boton--chico boton--secundario"
                        aria-label={t("Editar regla {valor}", { valor: r.valor })} onClick={() => abrir({ tipo: "instalacion", regla: r })}>
                        {t("Editar")}
                      </button>
                      <button type="button" className="boton boton--chico boton--secundario boton--peligro-suave"
                        aria-label={t("Eliminar regla {valor}", { valor: r.valor })}
                        onClick={() => { setAviso(null); setPorEliminar({ tipo: "instalacion", regla: r }); }}>
                        {t("Eliminar")}
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        <p className="ayuda">
          {t("Orden para elegir la instalación: N.º de cliente → texto en el ítem → texto en la dirección → instalación por defecto del proveedor → la única instalación, si hay una sola. Las reglas de un proveedor van antes que las generales.")}
        </p>
      </section>

      <ConfirmarEliminar
        abierto={porEliminar !== null}
        titulo={t("Eliminar regla")}
        textoBoton={t("Eliminar regla")}
        onCerrar={() => setPorEliminar(null)}
        eliminar={async () => {
          if (!porEliminar) return;
          if (porEliminar.tipo === "proveedor") await api.eliminarReglaProveedor(porEliminar.regla.id);
          else await api.eliminarReglaInstalacion(porEliminar.regla.id);
          setPorEliminar(null);
          listo(t("Regla eliminada."));
        }}
      >
        <p>{t("Las facturas que dependían de esta regla quedarán por asignar. Los registros ya creados no cambian.")}</p>
      </ConfirmarEliminar>

      <Dialogo abierto={panel.tipo !== "cerrado"} onCerrar={cerrar} variante="lateral"
        titulo={panel.tipo === "proveedor"
          ? (panel.regla ? t("Editar regla de proveedor") : t("Nueva regla de proveedor"))
          : panel.tipo === "instalacion" ? (panel.regla ? t("Editar regla de instalación") : t("Nueva regla de instalación")) : ""}>
        {panel.tipo === "proveedor" && (
          <FormProveedor key={panel.regla?.id ?? "nueva"} regla={panel.regla} inicial={panel.inicial}
            categorias={categorias} instalaciones={instalaciones} onListo={listo} onCancelar={cerrar} />
        )}
        {panel.tipo === "instalacion" && (
          <FormInstalacion key={panel.regla?.id ?? "nueva"} regla={panel.regla} inicial={panel.inicial}
            instalaciones={instalaciones} onListo={listo} onCancelar={cerrar} />
        )}
      </Dialogo>
    </div>
    </Marco>
  );
}
