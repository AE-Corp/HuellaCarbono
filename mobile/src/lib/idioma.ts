import AsyncStorage from "@react-native-async-storage/async-storage";
import { getLocales } from "expo-localization";
import { useSyncExternalStore } from "react";
import { AppState } from "react-native";
import { es, type Textos } from "./i18n/es";
import { ko } from "./i18n/ko";

export type { Textos };

// Idioma de la app. Como el tema (preferenciaTema.ts): seguir al teléfono o elegir uno en el menú.
// Para agregar un idioma: crear lib/i18n/<código>.ts con el tipo `Textos` y sumarlo aquí.
export type Idioma = "es" | "ko";
export type PreferenciaIdioma = "sistema" | Idioma;

const DICCIONARIOS: Record<Idioma, Textos> = { es, ko };

// Locale para formatear números (Intl).
export const LOCALE: Record<Idioma, string> = { es: "es-CL", ko: "ko-KR" };

// Cada idioma con su propio nombre, para que se reconozca aunque la app esté en otro.
export const NOMBRE_IDIOMA: Record<Idioma, string> = { es: "Español", ko: "한국어" };

const CLAVE = "huella.idioma";

// El primero de los idiomas preferidos del teléfono que la app tenga; si ninguno, español.
function idiomaDelSistema(): Idioma {
  for (const l of getLocales()) {
    if (l.languageCode && l.languageCode in DICCIONARIOS) return l.languageCode as Idioma;
  }
  return "es";
}

let preferencia: PreferenciaIdioma = "sistema";
let actual: Idioma = idiomaDelSistema();
const oyentes = new Set<() => void>();
const suscribir = (o: () => void) => { oyentes.add(o); return () => { oyentes.delete(o); }; };

function aplicar(p: PreferenciaIdioma) {
  preferencia = p;
  actual = p === "sistema" ? idiomaDelSistema() : p;
  oyentes.forEach((o) => o());
}

// En Android el idioma del teléfono puede cambiar con la app abierta: se revisa al volver a ella.
AppState.addEventListener("change", (estado) => {
  if (estado === "active" && preferencia === "sistema" && idiomaDelSistema() !== actual) aplicar("sistema");
});

// Al abrir la app. Si no se puede leer lo guardado, se sigue al teléfono.
export async function cargarPreferenciaIdioma() {
  try {
    const guardada = await AsyncStorage.getItem(CLAVE);
    if (guardada && guardada in DICCIONARIOS) aplicar(guardada as Idioma);
  } catch {
    // sin preferencia guardada
  }
}

// Fuera de componentes (api.ts, formato.ts): el idioma y los textos vigentes al momento de llamar.
export const idiomaActual = () => actual;
export const textos = (): Textos => DICCIONARIOS[actual];

// En componentes: los textos del idioma vigente; el componente se vuelve a dibujar al cambiarlo.
export function useTextos(): Textos {
  return DICCIONARIOS[useSyncExternalStore(suscribir, () => actual)];
}

export function usePreferenciaIdioma(): [PreferenciaIdioma, (p: PreferenciaIdioma) => void] {
  const valor = useSyncExternalStore(suscribir, () => preferencia);
  const cambiar = (p: PreferenciaIdioma) => {
    aplicar(p);
    AsyncStorage.setItem(CLAVE, p).catch(() => undefined); // si falla, vale solo hasta cerrar la app
  };
  return [valor, cambiar];
}
