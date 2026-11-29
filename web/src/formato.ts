import type { CodigoAlcance, Rol } from "./tipos";

const miles3 = new Intl.NumberFormat("es-CL", { minimumFractionDigits: 3, maximumFractionDigits: 3 });
const hasta2 = new Intl.NumberFormat("es-CL", { maximumFractionDigits: 2 });
const hasta3 = new Intl.NumberFormat("es-CL", { maximumFractionDigits: 3 });
const porcentaje = new Intl.NumberFormat("es-CL", { maximumFractionDigits: 0 });

export const formatoTonelada = (n: number) => miles3.format(n);
export const formatoKg = (n: number) => hasta2.format(n);
export const formatoCantidad = (n: number) => hasta3.format(n);
export const formatoPorcentaje = (fraccion: number) => `${porcentaje.format(fraccion * 100)} %`;
export const formatoFecha = (iso: string) => iso.split("-").reverse().join("/");

export const ALCANCES: Record<CodigoAlcance, { nombre: string; detalle: string; color: string }> = {
  "1": { nombre: "Alcance 1", detalle: "Emisiones directas", color: "var(--alcance-1)" },
  "2": { nombre: "Alcance 2", detalle: "Electricidad adquirida", color: "var(--alcance-2)" },
  "3": { nombre: "Alcance 3", detalle: "Cadena de valor", color: "var(--alcance-3)" },
};

export const ROLES: Record<Rol, { nombre: string; descripcion: string }> = {
  admin: { nombre: "Administrador", descripcion: "Gestiona los usuarios y todo el inventario." },
  analista: { nombre: "Analista", descripcion: "Crea, edita y calcula registros." },
  revisor: { nombre: "Revisor", descripcion: "Consulta el inventario. Por ahora sin permiso de edición." },
  auditor: { nombre: "Auditor", descripcion: "Consulta el inventario sin poder modificarlo." },
};

export const formatoFechaHora = (iso: string | null) =>
  iso ? new Date(iso).toLocaleString("es-CL", { dateStyle: "medium", timeStyle: "short" }) : "Nunca";

export const PAISES: [string, string][] = [
  ["CL", "Chile"], ["AR", "Argentina"], ["CO", "Colombia"], ["ES", "España"],
  ["MX", "México"], ["PE", "Perú"], ["UY", "Uruguay"], ["US", "Estados Unidos"],
];
