import { useState, type FormEvent } from "react";
import { api } from "../api";
import type { DatosLectura, InfoLectura, PruebaLectura } from "../tipos";
import { LOCALE, t, tn } from "../i18n";

// Conexión en la que Huella lee la base del cliente: datos de acceso, prueba y guardado.

const INTERVALOS: [number, string][] = [
  [15, t("Cada 15 minutos")], [30, t("Cada 30 minutos")], [60, t("Cada hora")], [120, t("Cada 2 horas")],
  [360, t("Cada 6 horas")], [720, t("Cada 12 horas")], [1440, t("Una vez al día")],
];

// Los comentarios del SQL se traducen; el resto se deja igual.
const SQL_EJEMPLO = `${t("-- En la base de datos del cliente (PostgreSQL), como administrador:")}
CREATE VIEW huella_facturas AS
  SELECT rut_emisor, tipo_dte, folio, xml, actualizada_en   ${t("-- xml: bytea con el DTE tal cual")}
  FROM factura;                                             ${t("-- ajusta a tu tabla")}
CREATE ROLE huella_lector LOGIN PASSWORD '${t("una-contraseña-larga")}';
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
      setError(e instanceof Error ? e.message : t("No se pudo probar la conexión."));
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
      setError(err instanceof Error ? err.message : t("No se pudo guardar la conexión."));
      setOcupado(null);
    }
  }

  return (
    <form className="formulario" onSubmit={guardar}>
      {props.modo === "crear" && (
        <label className="campo">
          <span>{t("Nombre")}</span>
          <input value={nombre} onChange={(e) => setNombre(e.target.value)} required minLength={2} maxLength={60}
            placeholder={t("Por ejemplo: ERP en la nube")} autoFocus />
          <small className="ayuda">{t("Aparece como autor en el historial de lo que se lea de esta base.")}</small>
        </label>
      )}

      <div className="form-lectura__fila">
        <label className="campo form-lectura__host">
          <span>{t("Servidor (host)")}</span>
          <input value={datos.host} onChange={(e) => cambiar("host", e.target.value)} required maxLength={255}
            placeholder="db.miempresa.cl" autoComplete="off" spellCheck={false} />
        </label>
        <label className="campo form-lectura__puerto">
          <span>{t("Puerto")}</span>
          <input type="number" min={1} max={65535} value={datos.puerto}
            onChange={(e) => cambiar("puerto", Number(e.target.value))} required />
        </label>
      </div>
      <label className="campo">
        <span>{t("Base de datos")}</span>
        <input value={datos.baseDatos} onChange={(e) => cambiar("baseDatos", e.target.value)} required maxLength={63}
          autoComplete="off" spellCheck={false} />
      </label>
      <div className="form-lectura__fila">
        <label className="campo">
          <span>{t("Usuario de solo lectura")}</span>
          <input value={datos.usuario} onChange={(e) => cambiar("usuario", e.target.value)} required maxLength={63}
            autoComplete="off" spellCheck={false} />
        </label>
        <label className="campo">
          <span>{t("Contraseña")}</span>
          <input type="password" value={datos.clave} onChange={(e) => cambiar("clave", e.target.value)}
            required={props.modo === "crear"} maxLength={200} autoComplete="new-password"
            placeholder={props.modo === "editar" ? t("Sin cambios") : undefined} />
        </label>
      </div>
      <div className="form-lectura__fila">
        <label className="campo">
          <span>{t("Vista")}</span>
          <input value={datos.vista} onChange={(e) => cambiar("vista", e.target.value)} required maxLength={127}
            spellCheck={false} />
        </label>
        <label className="campo">
          <span>{t("Leer")}</span>
          <select value={datos.intervaloMinutos} onChange={(e) => cambiar("intervaloMinutos", Number(e.target.value))}>
            {INTERVALOS.map(([m, etiqueta]) => <option key={m} value={m}>{etiqueta}</option>)}
          </select>
        </label>
      </div>
      <p className="ayuda">
        {t("La contraseña se guarda cifrada y no se vuelve a mostrar. Huella solo lee, y solo bases accesibles desde internet (por ejemplo RDS, Azure o Supabase).")}
      </p>

      <details className="form-lectura__ayuda">
        <summary>{t("¿Cómo preparo la base de datos?")}</summary>
        <p className="ayuda">
          {t("Crea una vista con estas cinco columnas y un usuario que solo pueda leerla. Huella no ve nada más.")}
        </p>
        <pre className="estado-conexion__codigo"><code>{SQL_EJEMPLO}</code></pre>
      </details>

      {prueba && (prueba.ok
        ? <p className="mensaje mensaje--ok" role="status">
            {tn(prueba.documentos, "Conecta. La vista tiene {n} factura.", "Conecta. La vista tiene {n} facturas.", { n: prueba.documentos.toLocaleString(LOCALE) })}
          </p>
        : <p className="mensaje mensaje--error" role="alert">{prueba.error.mensaje}</p>)}
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}

      <div className="formulario__acciones">
        <button className="boton boton--secundario" type="button" onClick={probar} disabled={ocupado !== null}>
          {ocupado === "probando" ? t("Probando…") : t("Probar conexión")}
        </button>
        <button className="boton" type="submit" disabled={ocupado !== null}>
          {ocupado === "guardando" ? t("Probando y guardando…") : props.modo === "crear" ? t("Crear conexión") : t("Guardar")}
        </button>
        <button className="boton boton--secundario" type="button" onClick={props.onCancelar} disabled={ocupado !== null}>
          {t("Cancelar")}
        </button>
      </div>
    </form>
  );
}
