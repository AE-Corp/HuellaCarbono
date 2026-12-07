import { LOCALE, t, tn } from "./i18n";
import type { CodigoAlcance, EstadoRegistro, Rol } from "./tipos";

const miles3 = new Intl.NumberFormat(LOCALE, { minimumFractionDigits: 3, maximumFractionDigits: 3 });
const hasta2 = new Intl.NumberFormat(LOCALE, { maximumFractionDigits: 2 });
const hasta3 = new Intl.NumberFormat(LOCALE, { maximumFractionDigits: 3 });
const hasta6 = new Intl.NumberFormat(LOCALE, { maximumFractionDigits: 6 });
const porcentaje = new Intl.NumberFormat(LOCALE, { maximumFractionDigits: 0 });

export const formatoTonelada = (n: number) => miles3.format(n);
export const formatoKg = (n: number) => hasta2.format(n);
export const formatoCantidad = (n: number) => hasta3.format(n);
export const formatoPorcentaje = (fraccion: number) => `${porcentaje.format(fraccion * 100)} %`;
// Factores de emisión: suelen tener más decimales (p. ej. 0,000231 kg CO₂e por kWh).
export const formatoFactor = (n: number) => hasta6.format(n);
export const formatoFecha = (iso: string) => iso.split("-").reverse().join("/");

export const ALCANCES: Record<CodigoAlcance, { nombre: string; detalle: string; color: string }> = {
  "1": { nombre: t("Alcance 1"), detalle: t("Emisiones directas"), color: "var(--alcance-1)" },
  "2": { nombre: t("Alcance 2"), detalle: t("Electricidad adquirida"), color: "var(--alcance-2)" },
  "3": { nombre: t("Alcance 3"), detalle: t("Cadena de valor"), color: "var(--alcance-3)" },
};

// Etiqueta y color de cada estado del flujo de revisión.
export const ESTADOS_REGISTRO: Record<EstadoRegistro, { nombre: string; tono: string }> = {
  borrador: { nombre: t("Borrador"), tono: "" },
  revisado: { nombre: t("Revisado"), tono: "estado--aviso" },
  aprobado: { nombre: t("Aprobado"), tono: "estado--ok" },
  bloqueado: { nombre: t("Bloqueado"), tono: "estado--alerta" },
};

export const ROLES: Record<Rol, { nombre: string; descripcion: string }> = {
  admin: { nombre: t("Administrador"), descripcion: t("Gestiona los usuarios y todo el inventario.") },
  analista: { nombre: t("Analista"), descripcion: t("Crea, edita y calcula registros.") },
  revisor: { nombre: t("Revisor"), descripcion: t("Revisa y aprueba los registros, o los rechaza con un motivo (vuelven a borrador).") },
  auditor: { nombre: t("Auditor"), descripcion: t("Consulta el inventario sin poder modificarlo.") },
};

export const formatoFechaHora = (iso: string | null) =>
  iso ? new Date(iso).toLocaleString(LOCALE, { dateStyle: "medium", timeStyle: "short" }) : t("Nunca");

export const PAISES: [string, string][] = [
  ["CL", t("Chile")], ["AR", t("Argentina")], ["CO", t("Colombia")], ["ES", t("España")],
  ["MX", t("México")], ["PE", t("Perú")], ["UY", t("Uruguay")], ["US", t("Estados Unidos")],
];

// Fechas en formato corto dd/mm/aa (historial de cambios: tabla y filtros).
const dos = (n: number) => String(n).padStart(2, "0");

// "2026-12-01" → "01/12/26"
export const formatoFechaCorta = (iso: string) => {
  const [a, m, d] = iso.split("-");
  return `${d}/${m}/${a.slice(2)}`;
};

export const formatoFechaHoraCorta = (iso: string) => {
  const f = new Date(iso);
  return `${dos(f.getDate())}/${dos(f.getMonth() + 1)}/${dos(f.getFullYear() % 100)} ${dos(f.getHours())}:${dos(f.getMinutes())}`;
};

// Mientras se escribe: deja solo los dígitos (hasta 6) y agrega las barras: "011226" → "01/12/26".
export const mascaraFechaCorta = (texto: string) => {
  const d = texto.replace(/\D/g, "").slice(0, 6);
  return [d.slice(0, 2), d.slice(2, 4), d.slice(4, 6)].filter(Boolean).join("/");
};

// "01/12/26" → "2026-12-01". Devuelve null si el texto no es una fecha real (p. ej. 31/02/26).
export const isoDesdeFechaCorta = (texto: string): string | null => {
  const m = /^(\d{2})\/(\d{2})\/(\d{2})$/.exec(texto.trim());
  if (!m) return null;
  const [dia, mes, anio] = [Number(m[1]), Number(m[2]), 2000 + Number(m[3])];
  const f = new Date(Date.UTC(anio, mes - 1, dia));
  if (f.getUTCFullYear() !== anio || f.getUTCMonth() !== mes - 1 || f.getUTCDate() !== dia) return null;
  return `${anio}-${dos(mes)}-${dos(dia)}`;
};

// Unidades como se escriben (los factores las guardan en minúsculas: kwh, m3, mmbtu).
const UNIDAD_VISIBLE: Record<string, string> = { kwh: "kWh", mwh: "MWh", gj: "GJ", m3: "m³", mmbtu: "MMBtu", usd: "USD" };
export const unidadVisible = (u: string) => UNIDAD_VISIBLE[u.toLowerCase()] ?? u;

// "hace 3 min", "hace 2 h", "hace 4 días" (estado de conexiones). Para fechas futuras o muy recientes: "recién".
export const formatoHace = (iso: string, ahora = Date.now()) => {
  const minutos = Math.floor((ahora - new Date(iso).getTime()) / 60000);
  if (minutos < 1) return t("recién");
  if (minutos < 60) return t("hace {n} min", { n: minutos });
  const horas = Math.floor(minutos / 60);
  if (horas < 24) return t("hace {n} h", { n: horas });
  const dias = Math.floor(horas / 24);
  return tn(dias, "hace 1 día", "hace {n} días");
};
