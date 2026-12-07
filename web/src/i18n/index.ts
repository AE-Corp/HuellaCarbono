import { createElement, Fragment, type ReactNode } from "react";
import { en } from "./en";
import { ko } from "./ko";

// Idiomas de la interfaz. El español está escrito en el código y es la clave de cada texto:
//   t("Cancelar")                                  → "Cancel" en inglés
//   t("Inventario {anio}", { anio })               → los valores se insertan en {llave}
//   tn(n, "1 registro", "{n} registros")           → singular o plural según n
//   tj("Se eliminará {nombre}.", { nombre: <strong>…</strong> }) → con elementos dentro del texto
// en.ts y ko.ts traducen esas claves; `npm run revisar-textos` avisa si falta alguna.
// Un texto sin traducción se muestra en español.
//
// El idioma se fija al cargar la página: cambiarlo guarda la preferencia y recarga, así también
// se traducen las listas que se arman una sola vez (títulos de página, roles, alcances…).

export type Idioma = "es" | "en" | "ko";
export type PreferenciaIdioma = "sistema" | Idioma;

const TRADUCCIONES: Record<Exclude<Idioma, "es">, Record<string, string>> = { en, ko };
const IDIOMAS: Idioma[] = ["es", "en", "ko"];

// Cada idioma con su propio nombre, para que se reconozca aunque la página esté en otro.
export const NOMBRE_IDIOMA: Record<Idioma, string> = { es: "Español", en: "English", ko: "한국어" };

const CLAVE = "idioma";

export function leerPreferenciaIdioma(): PreferenciaIdioma {
  try {
    const guardada = localStorage.getItem(CLAVE);
    if (guardada && (IDIOMAS as string[]).includes(guardada)) return guardada as Idioma;
  } catch {
    // Sin acceso al almacenamiento: se usa el del navegador.
  }
  return "sistema";
}

// El primero de los idiomas preferidos del navegador que la web tenga; si ninguno, español.
function idiomaDelNavegador(): Idioma {
  for (const l of navigator.languages ?? [navigator.language]) {
    const codigo = l.toLowerCase().split("-")[0];
    if ((IDIOMAS as string[]).includes(codigo)) return codigo as Idioma;
  }
  return "es";
}

export function cambiarIdioma(p: PreferenciaIdioma) {
  try {
    if (p === "sistema") localStorage.removeItem(CLAVE);
    else localStorage.setItem(CLAVE, p);
  } catch {
    // No se puede recordar: no hay cómo aplicarlo, porque el idioma se lee al cargar.
    return;
  }
  window.location.reload();
}

const preferencia = leerPreferenciaIdioma();
export const idioma: Idioma = preferencia === "sistema" ? idiomaDelNavegador() : preferencia;

// Locale para formatear números y fechas (Intl).
export const LOCALE = ({ es: "es-CL", en: "en-US", ko: "ko-KR" } as const)[idioma];

document.documentElement.lang = idioma;

type Valores = Record<string, string | number>;

function insertar(texto: string, valores?: Valores) {
  if (!valores) return texto;
  return texto.replace(/\{(\w+)\}/g, (marca, llave: string) => (llave in valores ? String(valores[llave]) : marca));
}

const traducir = (texto: string) => (idioma === "es" ? texto : TRADUCCIONES[idioma][texto] ?? texto);

export function t(texto: string, valores?: Valores): string {
  return insertar(traducir(texto), valores);
}

// Como t(), pero los valores pueden ser elementos (negritas, enlaces, código). Cada idioma los ubica donde corresponde.
export function tj(texto: string, valores: Record<string, ReactNode>): ReactNode {
  return traducir(texto).split(/(\{\w+\})/).map((parte, i) => {
    const llave = /^\{(\w+)\}$/.exec(parte)?.[1];
    return createElement(Fragment, { key: i }, llave !== undefined && llave in valores ? valores[llave] : parte);
  });
}

// Singular o plural. `{n}` se reemplaza por la cantidad.
export function tn(n: number, uno: string, varios: string, valores?: Valores): string {
  return t(n === 1 ? uno : varios, { n, ...valores });
}
