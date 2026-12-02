import { StyleSheet, Text, View } from "react-native";
import { useTema } from "@/lib/tema";

export function Mensaje({ tipo, texto }: { tipo: "error" | "ok" | "aviso"; texto: string }) {
  const t = useTema();
  const fondo = tipo === "error" ? t.alertaFondo : tipo === "ok" ? t.okFondo : t.avisoFondo;
  const borde = tipo === "error" ? t.alerta : tipo === "ok" ? t.alcance["1"] : t.alcance["3"];
  return (
    <View accessibilityRole={tipo === "error" ? "alert" : "text"} accessibilityLiveRegion="polite"
      style={[estilos.mensaje, { backgroundColor: fondo, borderLeftColor: borde }]}>
      <Text style={{ color: t.tinta, fontSize: 15, lineHeight: 21 }}>{texto}</Text>
    </View>
  );
}

const estilos = StyleSheet.create({
  mensaje: { padding: 12, borderRadius: 8, borderLeftWidth: 4 },
});
