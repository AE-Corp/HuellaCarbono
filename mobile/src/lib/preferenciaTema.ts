import AsyncStorage from "@react-native-async-storage/async-storage";
import { useEffect, useState } from "react";
import { Appearance } from "react-native";

// Tema elegido en el menú, como en la web: seguir al teléfono, o forzar claro u oscuro.
// Appearance.setColorScheme cambia el tema de toda la app (también alertas y teclado), y
// useColorScheme (lib/tema.ts) lo sigue, así que no hace falta otro contexto.
export type PreferenciaTema = "sistema" | "claro" | "oscuro";

const CLAVE = "huella.tema";
const ESQUEMA = { sistema: "auto", claro: "light", oscuro: "dark" } as const;

let actual: PreferenciaTema = "sistema";
const oyentes = new Set<(p: PreferenciaTema) => void>();

function aplicar(p: PreferenciaTema) {
  actual = p;
  Appearance.setColorScheme(ESQUEMA[p]);
  oyentes.forEach((o) => o(p));
}

// Al abrir la app. Si no se puede leer lo guardado, se sigue al teléfono.
export async function cargarPreferenciaTema() {
  try {
    const guardada = await AsyncStorage.getItem(CLAVE);
    if (guardada === "claro" || guardada === "oscuro") aplicar(guardada);
  } catch {
    // sin preferencia guardada
  }
}

export function usePreferenciaTema(): [PreferenciaTema, (p: PreferenciaTema) => void] {
  const [valor, setValor] = useState(actual);
  useEffect(() => {
    oyentes.add(setValor);
    return () => { oyentes.delete(setValor); };
  }, []);
  const cambiar = (p: PreferenciaTema) => {
    aplicar(p);
    AsyncStorage.setItem(CLAVE, p).catch(() => undefined); // si falla, vale solo hasta cerrar la app
  };
  return [valor, cambiar];
}
