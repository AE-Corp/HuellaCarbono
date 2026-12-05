import { useCallback, useEffect, useState, type FormEvent } from "react";
import { api } from "./api";
import { ConfirmarEliminar } from "./componentes/ConfirmarEliminar";
import { Dialogo } from "./componentes/Dialogo";
import { Icono } from "./componentes/Icono";
import { Marco } from "./componentes/Marco";
import { ProbarFactura } from "./componentes/ProbarFactura";
import type {
  CampoReglaInstalacion, Categoria, DatosReglaInstalacion, DatosReglaProveedor, Instalacion, ReglaInstalacion,
  ReglaProveedor, Reglas as ListaReglas,
} from "./tipos";

// Reglas para convertir facturas electrónicas en registros de actividad. Spec: SPEC-reglas-asignacion.md
const CAMPOS: Record<CampoReglaInstalacion, { nombre: string; ayuda: string }> = {
  codigo_cliente: { nombre: "N.º de cliente", ayuda: "El código que el proveedor pone en la factura (CdgIntRecep). Debe ser igual." },
  item: { nombre: "Texto en el ítem", ayuda: "Texto que aparece en el nombre o la descripción del ítem, por ejemplo el N.º de medidor." },
  direccion: { nombre: "Texto en la dirección", ayuda: "Texto que aparece en la dirección del receptor de la factura." },
};
const UNIDADES = ["kwh", "mwh", "l", "gal", "m3", "gj", "mmbtu", "km", "mi", "kg", "t", "lb", "usd"];
const mensajeDe = (e: unknown, defecto: string) => (e instanceof Error ? e.message : defecto);

type Panel =
  | { tipo: "cerrado" }
  | { tipo: "proveedor"; regla?: ReglaProveedor; inicial?: Partial<DatosReglaProveedor> }
  | { tipo: "instalacion"; regla?: ReglaInstalacion; inicial?: Partial<DatosReglaInstalacion> };

type PorEliminar = { tipo: "proveedor"; regla: ReglaProveedor } | { tipo: "instalacion"; regla: ReglaInstalacion };

function Acciones({ enviando, texto, onCancelar }: { enviando: boolean; texto: string; onCancelar: () => void }) {
  return (
    <div className="formulario__acciones">
      <button className="boton boton--ancho" type="submit" disabled={enviando}>{enviando ? "Guardando…" : texto}</button>
      <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>Cancelar</button>
    </div>
  );
}

function FormProveedor({ regla, inicial, categorias, instalaciones, onListo, onCancelar }: {
  regla?: ReglaProveedor;
  inicial?: Partial<DatosReglaProveedor>;
  categorias: Categoria[];
  instalaciones: Instalacion[];
  onListo: (aviso: string) => void;
  onCancelar: () => void;
}) {
  const [d, setD] = useState<DatosReglaProveedor>({
    rutEmisor: regla?.rutEmisor ?? inicial?.rutEmisor ?? "",
    nombre: regla?.nombre ?? inicial?.nombre ?? "",
    itemContiene: regla?.itemContiene ?? inicial?.itemContiene ?? "",
    categoriaId: regla?.categoriaId ?? inicial?.categoriaId ?? null,
    unidad: regla?.unidad ?? inicial?.unidad ?? null,
    instalacionId: regla?.instalacionId ?? inicial?.instalacionId ?? null,
  });
  const [error, setError] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setEnviando(true);
    try {
      const datos = { ...d, nombre: d.nombre?.trim() || null };
      if (regla) await api.editarReglaProveedor(regla.id, datos);
      else await api.crearReglaProveedor(datos);
      onListo(regla ? "Regla de proveedor actualizada." : "Regla de proveedor creada.");
    } catch (err) {
      setError(mensajeDe(err, "No se pudo guardar la regla."));
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <div className="campo-par">
        <label className="campo">
          <span>RUT del proveedor</span>
          <input value={d.rutEmisor} onChange={(e) => setD({ ...d, rutEmisor: e.target.value })} required maxLength={14}
            placeholder="76111111-6" />
        </label>
        <label className="campo">
          <span>Nombre (opcional)</span>
          <input value={d.nombre ?? ""} onChange={(e) => setD({ ...d, nombre: e.target.value })} maxLength={120} />
        </label>
      </div>
      <label className="campo">
        <span>Categoría</span>
        <select value={d.categoriaId ?? ""} required
          onChange={(e) => setD({ ...d, categoriaId: e.target.value ? Number(e.target.value) : null })}>
          <option value="">Elige una categoría</option>
          {categorias.map((c) => <option key={c.id} value={c.id}>Alcance {c.alcance} · {c.nombre}</option>)}
        </select>
      </label>
      <label className="campo">
        <span>El ítem contiene (opcional)</span>
        <input value={d.itemContiene} onChange={(e) => setD({ ...d, itemContiene: e.target.value })} maxLength={100}
          placeholder="energía activa, diésel…" />
        <small className="ayuda">
          Solo los ítems cuyo nombre o descripción contienen este texto se registran con esta categoría. Vacío = cualquier
          ítem. Los ítems sin regla (cargo fijo, arriendo de medidor) se ignoran.
        </small>
      </label>
      <div className="campo-par">
        <label className="campo">
          <span>Unidad si el ítem no trae una</span>
          <select value={d.unidad ?? ""} onChange={(e) => setD({ ...d, unidad: e.target.value || null })}>
            <option value="">La del ítem</option>
            {UNIDADES.map((u) => <option key={u} value={u}>{u}</option>)}
          </select>
        </label>
        <label className="campo">
          <span>Instalación por defecto</span>
          <select value={d.instalacionId ?? ""}
            onChange={(e) => setD({ ...d, instalacionId: e.target.value ? Number(e.target.value) : null })}>
            <option value="">Según reglas de instalación</option>
            {instalaciones.map((i) => <option key={i.id} value={i.id}>{i.nombre}</option>)}
          </select>
        </label>
      </div>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <Acciones enviando={enviando} texto={regla ? "Guardar cambios" : "Crear regla"} onCancelar={onCancelar} />
    </form>
  );
}

function FormInstalacion({ regla, inicial, instalaciones, onListo, onCancelar }: {
  regla?: ReglaInstalacion;
  inicial?: Partial<DatosReglaInstalacion>;
  instalaciones: Instalacion[];
  onListo: (aviso: string) => void;
  onCancelar: () => void;
}) {
  const [d, setD] = useState<DatosReglaInstalacion>({
    campo: regla?.campo ?? inicial?.campo ?? "codigo_cliente",
    valor: regla?.valor ?? inicial?.valor ?? "",
    rutEmisor: regla?.rutEmisor ?? inicial?.rutEmisor ?? "",
    instalacionId: regla?.instalacionId ?? inicial?.instalacionId ?? null,
  });
  const [error, setError] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);

  async function enviar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setEnviando(true);
    try {
      const datos = { ...d, rutEmisor: d.rutEmisor?.trim() || null };
      if (regla) await api.editarReglaInstalacion(regla.id, datos);
      else await api.crearReglaInstalacion(datos);
      onListo(regla ? "Regla de instalación actualizada." : "Regla de instalación creada.");
    } catch (err) {
      setError(mensajeDe(err, "No se pudo guardar la regla."));
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <label className="campo">
        <span>Se reconoce por</span>
        <select value={d.campo} onChange={(e) => setD({ ...d, campo: e.target.value as CampoReglaInstalacion })}>
          {(Object.keys(CAMPOS) as CampoReglaInstalacion[]).map((c) => <option key={c} value={c}>{CAMPOS[c].nombre}</option>)}
        </select>
        <small className="ayuda">{CAMPOS[d.campo].ayuda}</small>
      </label>
      <label className="campo">
        <span>Valor</span>
        <input value={d.valor} onChange={(e) => setD({ ...d, valor: e.target.value })} required maxLength={100} />
      </label>
      <label className="campo">
        <span>Solo para el proveedor con RUT (opcional)</span>
        <input value={d.rutEmisor ?? ""} onChange={(e) => setD({ ...d, rutEmisor: e.target.value })} maxLength={14}
          placeholder="Cualquier proveedor" />
      </label>
      <label className="campo">
        <span>Instalación</span>
        <select value={d.instalacionId ?? ""} required
          onChange={(e) => setD({ ...d, instalacionId: e.target.value ? Number(e.target.value) : null })}>
          <option value="">Elige una instalación</option>
          {instalaciones.map((i) => <option key={i.id} value={i.id}>{i.nombre}</option>)}
        </select>
      </label>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <Acciones enviando={enviando} texto={regla ? "Guardar cambios" : "Crear regla"} onCancelar={onCancelar} />
    </form>
  );
}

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
      setError(mensajeDe(e, "No se pudieron cargar las reglas."));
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
          <h1 className="cabecera__titulo">Reglas de facturas</h1>
          <p className="cabecera__texto">
            Indican cómo convertir las facturas electrónicas de cada proveedor en registros de actividad: qué categoría
            son, qué ítem trae el consumo y a qué instalación corresponden. Si falta una regla, la factura queda por asignar.
          </p>
        </div>
      </header>

      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      {aviso && <p className="mensaje mensaje--ok" role="status">{aviso}</p>}

      <section className="seccion" aria-labelledby="titulo-probar">
        <div className="seccion__barra">
          <h2 id="titulo-probar" className="seccion__titulo">Probar con una factura</h2>
        </div>
        <ProbarFactura recargar={version}
          crearReglaProveedor={(inicial) => abrir({ tipo: "proveedor", inicial })}
          crearReglaInstalacion={(inicial) => abrir({ tipo: "instalacion", inicial })} />
      </section>

      <section className="seccion" aria-labelledby="titulo-proveedores">
        <div className="seccion__barra">
          <h2 id="titulo-proveedores" className="seccion__titulo">
            Proveedores
            <span className="seccion__contador">{reglas.proveedores.length}</span>
          </h2>
          <button className="boton boton--secundario" type="button" onClick={() => abrir({ tipo: "proveedor" })}>
            <Icono nombre="mas" />
            Nueva regla de proveedor
          </button>
        </div>
        {cargando ? <p className="vacio">Cargando reglas…</p> : reglas.proveedores.length === 0 ? (
          <p className="vacio">Todavía no hay reglas de proveedor. Prueba una factura arriba para crear la primera con sus datos.</p>
        ) : (
          <div className="tabla__envoltorio">
            <table className="tabla">
              <caption className="solo-lectores">Reglas de proveedor</caption>
              <thead>
                <tr>
                  <th scope="col">Proveedor</th>
                  <th scope="col">Ítem contiene</th>
                  <th scope="col">Categoría</th>
                  <th scope="col">Unidad</th>
                  <th scope="col">Instalación por defecto</th>
                  <th scope="col"><span className="solo-lectores">Acciones</span></th>
                </tr>
              </thead>
              <tbody>
                {reglas.proveedores.map((r) => (
                  <tr key={r.id}>
                    <td>{r.nombre ?? r.rutEmisor}{r.nombre && <small className="ayuda"> · {r.rutEmisor}</small>}</td>
                    <td>{r.itemContiene || <span className="ayuda">Cualquier ítem</span>}</td>
                    <td>{r.categoria}</td>
                    <td>{r.unidad ?? <span className="ayuda">La del ítem</span>}</td>
                    <td>{r.instalacion ?? <span className="ayuda">Según reglas</span>}</td>
                    <td className="tabla__acciones">
                      <button type="button" className="boton boton--chico boton--secundario"
                        aria-label={`Editar regla de ${r.nombre ?? r.rutEmisor}`} onClick={() => abrir({ tipo: "proveedor", regla: r })}>
                        Editar
                      </button>
                      <button type="button" className="boton boton--chico boton--secundario boton--peligro-suave"
                        aria-label={`Eliminar regla de ${r.nombre ?? r.rutEmisor}`}
                        onClick={() => { setAviso(null); setPorEliminar({ tipo: "proveedor", regla: r }); }}>
                        Eliminar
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
            Instalaciones
            <span className="seccion__contador">{reglas.instalaciones.length}</span>
          </h2>
          <button className="boton boton--secundario" type="button" onClick={() => abrir({ tipo: "instalacion" })}>
            <Icono nombre="mas" />
            Nueva regla de instalación
          </button>
        </div>
        {!cargando && reglas.instalaciones.length === 0 ? (
          <p className="vacio">
            Sin reglas de instalación se usa la instalación por defecto del proveedor
            {instalaciones.length === 1 ? ` o, como hay una sola, «${instalaciones[0].nombre}».` : "."}
          </p>
        ) : !cargando && (
          <div className="tabla__envoltorio">
            <table className="tabla">
              <caption className="solo-lectores">Reglas de instalación</caption>
              <thead>
                <tr>
                  <th scope="col">Se reconoce por</th>
                  <th scope="col">Valor</th>
                  <th scope="col">Proveedor</th>
                  <th scope="col">Instalación</th>
                  <th scope="col"><span className="solo-lectores">Acciones</span></th>
                </tr>
              </thead>
              <tbody>
                {reglas.instalaciones.map((r) => (
                  <tr key={r.id}>
                    <td>{CAMPOS[r.campo].nombre}</td>
                    <td><code>{r.valor}</code></td>
                    <td>{r.rutEmisor ? (r.proveedor ?? r.rutEmisor) : <span className="ayuda">Cualquiera</span>}</td>
                    <td>{r.instalacion}</td>
                    <td className="tabla__acciones">
                      <button type="button" className="boton boton--chico boton--secundario"
                        aria-label={`Editar regla ${r.valor}`} onClick={() => abrir({ tipo: "instalacion", regla: r })}>
                        Editar
                      </button>
                      <button type="button" className="boton boton--chico boton--secundario boton--peligro-suave"
                        aria-label={`Eliminar regla ${r.valor}`}
                        onClick={() => { setAviso(null); setPorEliminar({ tipo: "instalacion", regla: r }); }}>
                        Eliminar
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        <p className="ayuda">
          Orden para elegir la instalación: N.º de cliente → texto en el ítem → texto en la dirección → instalación por
          defecto del proveedor → la única instalación, si hay una sola. Las reglas de un proveedor van antes que las generales.
        </p>
      </section>

      <ConfirmarEliminar
        abierto={porEliminar !== null}
        titulo="Eliminar regla"
        textoBoton="Eliminar regla"
        onCerrar={() => setPorEliminar(null)}
        eliminar={async () => {
          if (!porEliminar) return;
          if (porEliminar.tipo === "proveedor") await api.eliminarReglaProveedor(porEliminar.regla.id);
          else await api.eliminarReglaInstalacion(porEliminar.regla.id);
          setPorEliminar(null);
          listo("Regla eliminada.");
        }}
      >
        <p>Las facturas que dependían de esta regla quedarán por asignar. Los registros ya creados no cambian.</p>
      </ConfirmarEliminar>

      <Dialogo abierto={panel.tipo !== "cerrado"} onCerrar={cerrar} variante="lateral"
        titulo={panel.tipo === "proveedor"
          ? (panel.regla ? "Editar regla de proveedor" : "Nueva regla de proveedor")
          : panel.tipo === "instalacion" ? (panel.regla ? "Editar regla de instalación" : "Nueva regla de instalación") : ""}>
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
