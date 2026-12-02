import { useColorScheme } from "react-native";

// Mismos colores que la web (web/src/estilos.css), en claro y oscuro.
const claro = {
  fondo: "#e7ece8",
  superficie: "#f5f7f4",
  campo: "#fbfcfa",
  tinta: "#13201d",
  tintaSuave: "#4a5b56",
  linea: "#bfcbc4",
  bordeCampo: "#8a9d96",
  accion: "#13201d",
  accionTexto: "#f5f7f4",
  alerta: "#9a3524",
  alertaFondo: "#f3e1dc",
  avisoFondo: "#f1e7cc",
  okFondo: "#dbe9e2",
  foco: "#2a62c9",
  alcance: { "1": "#17594a", "2": "#3a76ab", "3": "#b07c20" },
};

const oscuro: typeof claro = {
  fondo: "#111315",
  superficie: "#181b1e",
  campo: "#1d2125",
  tinta: "#e7e9ec",
  tintaSuave: "#9ba3ad",
  linea: "#2a2f35",
  bordeCampo: "#68717b",
  accion: "#e7e9ec",
  accionTexto: "#111315",
  alerta: "#e8806d",
  alertaFondo: "#3a211c",
  avisoFondo: "#3a3220",
  okFondo: "#1d3229",
  foco: "#7aa7f5",
  alcance: { "1": "#3fa88b", "2": "#5d9cd8", "3": "#d3a24d" },
};

export type Tema = typeof claro;

export function useTema(): Tema {
  return useColorScheme() === "dark" ? oscuro : claro;
}
