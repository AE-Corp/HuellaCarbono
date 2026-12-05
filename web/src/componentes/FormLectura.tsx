import { useState, type FormEvent } from "react";
import { api } from "../api";
import type { DatosLectura, InfoLectura, PruebaLectura } from "../tipos";

// Conexión en la que Huella lee la base del cliente (SPEC-conexion-lectura.md): datos de acceso, prueba y guardado.

const INTERVALOS: [number, string][] = [
  [15, "Cada 15 minutos"], [30, "Cada 30 minutos"], [60, "Cada hora"], [120, "Cada 2 horas"],
  [360, "Cada 6 horas"], [720, "Cada 12 horas"], [1440, "Una vez al día"],
];

const SQL_EJEMPLO = `-- En la base de datos del cliente (PostgreSQL), como administrador:
CREATE VIEW huella_facturas AS
  SELECT rut_emisor, tipo_dte, folio, xml, actualizada_en   -- xml: bytea con el DTE tal cual
  FROM factura;                                             -- ajusta a tu tabla
CREATE ROLE huella_lector LOGIN PASSWORD 'una-contraseña-larga';
GRANT SELECT ON huella_facturas TO huella_lector;`;

type Props =
  | { modo: "crear"; onGuardado: (nombre: string) => void; onCancelar: () => void }
  | { modo: "editar"; conexionId: number; actual: InfoLectura; onGuardado: (nombre: string) => void; onCancelar: () => void };

export function FormLectura(props: Props) {
  const actual = props.modo === "editar" ? props.actual : null;
  const [nombre, setNombre] = useState("");
  const [datos, setDatos] = useState<DatosLectura>({
    host: actual?.host ?? "",
    puerto: actual?.puerto ?? 5432,
    baseDatos: actual?.baseDatos ?? "",
    usuario: actual?.usuario ?? "",
    clave: "",
    vista: actual?.vista ?? "huella_facturas",
    intervaloMinutos: actual?.intervaloMinutos ?? 60,
  });
  const [prueba, setPrueba] = useState<PruebaLectura | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [ocupado, setOcupado] = useState<"probando" | "guardando" | null>(null);

  const cambiar = <K extends keyof DatosLectura>(campo: K, valor: DatosLectura[K]) => {
    setDatos((d) => ({ ...d, [campo]: valor }));
    setPrueba(null);   // una prueba vieja ya no dice nada de los datos nuevos
  };
  const conId = (): DatosLectura => (props.modo === "editar" ? { ...datos, conexionId: props.conexionId } : datos);

  async function probar() {
    setError(null);
    setOcupado("probando");
    try {
      setPrueba(await api.probarLectura(conId()));
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo probar la conexión.");
    } finally {
      setOcupado(null);
    }
  }

  async function guardar(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setOcupado("guardando");
    try {
      // El servidor vuelve a probar antes de guardar: si algo cambió, responde con el motivo.
      if (props.modo === "crear") {
        const creada = await api.crearConexionLectura(nombre, datos);
        props.onGuardado(creada.nombre);
      } else {
        await api.editarLectura(props.conexionId, datos);
        props.onGuardado("");
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : "No se pudo guardar la conexión.");
      setOcupado(null);
    }
  }

  return (
    <form className="formulario" onSubmit={guardar}>
      {props.modo === "crear" && (
        <label className="campo">
          <span>Nombre</span>
          <input value={nombre} onChange={(e) => setNombre(e.target.value)} required minLength={2} maxLength={60}
            placeholder="Por ejemplo: ERP en la nube" autoFocus />
          <small className="ayuda">Aparece como autor en el historial de lo que se lea de esta base.</small>
        </label>
      )}

      <div className="form-lectura__fila">
        <label className="campo form-lectura__host">
          <span>Servidor (host)</span>
          <input value={datos.host} onChange={(e) => cambiar("host", e.target.value)} required maxLength={255}
            placeholder="db.miempresa.cl" autoComplete="off" spellCheck={false} />
        </label>
        <label className="campo form-lectura__puerto">
          <span>Puerto</span>
          <input type="number" min={1} max={65535} value={datos.puerto}
            onChange={(e) => cambiar("puerto", Number(e.target.value))} required />
        </label>
      </div>
      <label className="campo">
        <span>Base de datos</span>
        <input value={datos.baseDatos} onChange={(e) => cambiar("baseDatos", e.target.value)} required maxLength={63}
          autoComplete="off" spellCheck={false} />
      </label>
      <div className="form-lectura__fila">
        <label className="campo">
          <span>Usuario de solo lectura</span>
          <input value={datos.usuario} onChange={(e) => cambiar("usuario", e.target.value)} required maxLength={63}
            autoComplete="off" spellCheck={false} />
        </label>
        <label className="campo">
          <span>Contraseña</span>
          <input type="password" value={datos.clave} onChange={(e) => cambiar("clave", e.target.value)}
            required={props.modo === "crear"} maxLength={200} autoComplete="new-password"
            placeholder={props.modo === "editar" ? "Sin cambios" : undefined} />
        </label>
      </div>
      <div className="form-lectura__fila">
        <label className="campo">
          <span>Vista</span>
          <input value={datos.vista} onChange={(e) => cambiar("vista", e.target.value)} required maxLength={127}
            spellCheck={false} />
        </label>
        <label className="campo">
          <span>Leer</span>
          <select value={datos.intervaloMinutos} onChange={(e) => cambiar("intervaloMinutos", Number(e.target.value))}>
            {INTERVALOS.map(([m, t]) => <option key={m} value={m}>{t}</option>)}
          </select>
        </label>
      </div>
      <p className="ayuda">
        La contraseña se guarda cifrada y no se vuelve a mostrar. Huella solo lee, y solo bases accesibles desde
        internet (por ejemplo RDS, Azure o Supabase).
      </p>

      <details className="form-lectura__ayuda">
        <summary>¿Cómo preparo la base de datos?</summary>
        <p className="ayuda">
          Crea una vista con estas cinco columnas y un usuario que solo pueda leerla. Huella no ve nada más.
        </p>
        <pre className="estado-conexion__codigo"><code>{SQL_EJEMPLO}</code></pre>
      </details>

      {prueba && (prueba.ok
        ? <p className="mensaje mensaje--ok" role="status">
            Conecta. La vista tiene {prueba.documentos.toLocaleString("es-CL")} {prueba.documentos === 1 ? "factura" : "facturas"}.
          </p>
        : <p className="mensaje mensaje--error" role="alert">{prueba.error.mensaje}</p>)}
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}

      <div className="formulario__acciones">
        <button className="boton boton--secundario" type="button" onClick={probar} disabled={ocupado !== null}>
          {ocupado === "probando" ? "Probando…" : "Probar conexión"}
        </button>
        <button className="boton" type="submit" disabled={ocupado !== null}>
          {ocupado === "guardando" ? "Probando y guardando…" : props.modo === "crear" ? "Crear conexión" : "Guardar"}
        </button>
        <button className="boton boton--secundario" type="button" onClick={props.onCancelar} disabled={ocupado !== null}>
          Cancelar
        </button>
      </div>
    </form>
  );
}
