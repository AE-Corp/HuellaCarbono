import { LOCALE, idiomaActual } from "./idioma";

// Números con la puntuación del idioma de la app (es: 1.234,5 · ko: 1,234.5). Los nombres de roles,
// alcances y estados están en los diccionarios (lib/i18n).
const OPCIONES = {
  kg: { maximumFractionDigits: 1 },
  toneladas: { minimumFractionDigits: 1, maximumFractionDigits: 3 },
  cantidad: { maximumFractionDigits: 4 },
} satisfies Record<string, Intl.NumberFormatOptions>;

const formateadores = new Map<string, Intl.NumberFormat>();
function formatear(tipo: keyof typeof OPCIONES, v: number) {
  const locale = LOCALE[idiomaActual()];
  const clave = `${locale}|${tipo}`;
  let f = formateadores.get(clave);
  if (!f) formateadores.set(clave, (f = new Intl.NumberFormat(locale, OPCIONES[tipo])));
  return f.format(v);
}

export const formatoKg = (v: number) => formatear("kg", v);
export const formatoTonelada = (v: number) => formatear("toneladas", v);
export const formatoCantidad = (v: number) => formatear("cantidad", v);

const UNIDAD_VISIBLE: Record<string, string> = {
  kwh: "kWh", mwh: "MWh", gj: "GJ", m3: "m³", mmbtu: "MMBtu", usd: "USD",
};
export const unidadVisible = (u: string) => UNIDAD_VISIBLE[u.toLowerCase()] ?? u;

// AAAA-MM-DD → dd/mm/aaaa
export const fechaVisible = (iso: string) => {
  const [a, m, d] = iso.split("-");
  return `${d}/${m}/${a}`;
};

// Máscara mientras se escribe: solo dígitos y las barras en su lugar (dd/mm/aaaa).
export function mascaraFecha(texto: string): string {
  const d = texto.replace(/\D/g, "").slice(0, 8);
  if (d.length <= 2) return d;
  if (d.length <= 4) return `${d.slice(0, 2)}/${d.slice(2)}`;
  return `${d.slice(0, 2)}/${d.slice(2, 4)}/${d.slice(4)}`;
}

// dd/mm/aaaa → AAAA-MM-DD, o null si no es una fecha real.
export function isoDesdeFecha(texto: string): string | null {
  const m = /^(\d{2})\/(\d{2})\/(\d{4})$/.exec(texto);
  if (!m) return null;
  const [, d, mes, a] = m;
  const fecha = new Date(Number(a), Number(mes) - 1, Number(d));
  if (fecha.getFullYear() !== Number(a) || fecha.getMonth() !== Number(mes) - 1 || fecha.getDate() !== Number(d)) return null;
  return `${a}-${mes}-${d}`;
}

// "1.234,5" o "1234.5" → número; null si no es válido.
export function leerCantidad(texto: string): number | null {
  const t = texto.trim().replace(/\s/g, "");
  if (!t) return null;
  const normal = t.includes(",") ? t.replace(/\./g, "").replace(",", ".") : t;
  const v = Number(normal);
  return Number.isFinite(v) ? v : null;
}
