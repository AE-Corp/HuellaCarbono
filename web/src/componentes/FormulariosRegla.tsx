import { useState, type FormEvent } from "react";
import { api } from "../api";
import type {
  CampoReglaInstalacion, Categoria, DatosReglaInstalacion, DatosReglaProveedor, Instalacion, ReglaInstalacion,
  ReglaProveedor,
} from "../tipos";
import { t } from "../i18n";

// Formularios de las reglas de facturas. Los usan «Reglas de facturas» y «Facturas recibidas» (para resolver lo
// «por asignar» con los datos de la factura ya puestos).
export const CAMPOS: Record<CampoReglaInstalacion, { nombre: string; ayuda: string }> = {
  codigo_cliente: { nombre: t("N.º de cliente"), ayuda: t("El código que el proveedor pone en la factura (CdgIntRecep). Debe ser igual.") },
  item: { nombre: t("Texto en el ítem"), ayuda: t("Texto que aparece en el nombre o la descripción del ítem, por ejemplo el N.º de medidor.") },
  direccion: { nombre: t("Texto en la dirección"), ayuda: t("Texto que aparece en la dirección del receptor de la factura.") },
};
export const UNIDADES = ["kwh", "mwh", "l", "gal", "m3", "gj", "mmbtu", "km", "mi", "kg", "t", "lb", "usd"];
const mensajeDe = (e: unknown, defecto: string) => (e instanceof Error ? e.message : defecto);

function Acciones({ enviando, texto, onCancelar }: { enviando: boolean; texto: string; onCancelar: () => void }) {
  return (
    <div className="formulario__acciones">
      <button className="boton boton--ancho" type="submit" disabled={enviando}>{enviando ? t("Guardando…") : texto}</button>
      <button className="boton boton--secundario" type="button" onClick={onCancelar} disabled={enviando}>{t("Cancelar")}</button>
    </div>
  );
}

export function FormProveedor({ regla, inicial, categorias, instalaciones, onListo, onCancelar }: {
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
      onListo(regla ? t("Regla de proveedor actualizada.") : t("Regla de proveedor creada."));
    } catch (err) {
      setError(mensajeDe(err, t("No se pudo guardar la regla.")));
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <div className="campo-par">
        <label className="campo">
          <span>{t("RUT del proveedor")}</span>
          <input value={d.rutEmisor} onChange={(e) => setD({ ...d, rutEmisor: e.target.value })} required maxLength={14}
            placeholder="76111111-6" />
        </label>
        <label className="campo">
          <span>{t("Nombre (opcional)")}</span>
          <input value={d.nombre ?? ""} onChange={(e) => setD({ ...d, nombre: e.target.value })} maxLength={120} />
        </label>
      </div>
      <label className="campo">
        <span>{t("Categoría")}</span>
        <select value={d.categoriaId ?? ""} required
          onChange={(e) => setD({ ...d, categoriaId: e.target.value ? Number(e.target.value) : null })}>
          <option value="">{t("Elige una categoría")}</option>
          {categorias.map((c) => <option key={c.id} value={c.id}>{t("Alcance {n}", { n: c.alcance })} · {c.nombre}</option>)}
        </select>
      </label>
      <label className="campo">
        <span>{t("El ítem contiene (opcional)")}</span>
        <input value={d.itemContiene} onChange={(e) => setD({ ...d, itemContiene: e.target.value })} maxLength={100}
          placeholder={t("energía activa, diésel…")} />
        <small className="ayuda">
          {t("Solo los ítems cuyo nombre o descripción contienen este texto se registran con esta categoría. Vacío = cualquier ítem. Los ítems sin regla (cargo fijo, arriendo de medidor) se ignoran.")}
        </small>
      </label>
      <div className="campo-par">
        <label className="campo">
          <span>{t("Unidad si el ítem no trae una")}</span>
          <select value={d.unidad ?? ""} onChange={(e) => setD({ ...d, unidad: e.target.value || null })}>
            <option value="">{t("La del ítem")}</option>
            {UNIDADES.map((u) => <option key={u} value={u}>{u}</option>)}
          </select>
        </label>
        <label className="campo">
          <span>{t("Instalación por defecto")}</span>
          <select value={d.instalacionId ?? ""}
            onChange={(e) => setD({ ...d, instalacionId: e.target.value ? Number(e.target.value) : null })}>
            <option value="">{t("Según reglas de instalación")}</option>
            {instalaciones.map((i) => <option key={i.id} value={i.id}>{i.nombre}</option>)}
          </select>
        </label>
      </div>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <Acciones enviando={enviando} texto={regla ? t("Guardar cambios") : t("Crear regla")} onCancelar={onCancelar} />
    </form>
  );
}

export function FormInstalacion({ regla, inicial, instalaciones, onListo, onCancelar }: {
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
      onListo(regla ? t("Regla de instalación actualizada.") : t("Regla de instalación creada."));
    } catch (err) {
      setError(mensajeDe(err, t("No se pudo guardar la regla.")));
      setEnviando(false);
    }
  }

  return (
    <form className="formulario" onSubmit={enviar}>
      <label className="campo">
        <span>{t("Se reconoce por")}</span>
        <select value={d.campo} onChange={(e) => setD({ ...d, campo: e.target.value as CampoReglaInstalacion })}>
          {(Object.keys(CAMPOS) as CampoReglaInstalacion[]).map((c) => <option key={c} value={c}>{CAMPOS[c].nombre}</option>)}
        </select>
        <small className="ayuda">{CAMPOS[d.campo].ayuda}</small>
      </label>
      <label className="campo">
        <span>{t("Valor")}</span>
        <input value={d.valor} onChange={(e) => setD({ ...d, valor: e.target.value })} required maxLength={100} />
      </label>
      <label className="campo">
        <span>{t("Solo para el proveedor con RUT (opcional)")}</span>
        <input value={d.rutEmisor ?? ""} onChange={(e) => setD({ ...d, rutEmisor: e.target.value })} maxLength={14}
          placeholder={t("Cualquier proveedor")} />
      </label>
      <label className="campo">
        <span>{t("Instalación")}</span>
        <select value={d.instalacionId ?? ""} required
          onChange={(e) => setD({ ...d, instalacionId: e.target.value ? Number(e.target.value) : null })}>
          <option value="">{t("Elige una instalación")}</option>
          {instalaciones.map((i) => <option key={i.id} value={i.id}>{i.nombre}</option>)}
        </select>
      </label>
      {error && <p className="mensaje mensaje--error" role="alert">{error}</p>}
      <Acciones enviando={enviando} texto={regla ? t("Guardar cambios") : t("Crear regla")} onCancelar={onCancelar} />
    </form>
  );
}

