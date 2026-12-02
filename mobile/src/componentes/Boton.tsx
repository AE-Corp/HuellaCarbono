import { ActivityIndicator, Pressable, StyleSheet, Text, type StyleProp, type ViewStyle } from "react-native";
import { useTema } from "@/lib/tema";

type Props = {
  texto: string;
  onPress: () => void;
  variante?: "principal" | "secundario" | "peligro";
  deshabilitado?: boolean;
  cargando?: boolean;
  estilo?: StyleProp<ViewStyle>;
};

// Botón de al menos 48 px de alto: cómodo al tacto con guantes o en movimiento.
export function Boton({ texto, onPress, variante = "principal", deshabilitado, cargando, estilo }: Props) {
  const t = useTema();
  const inactivo = deshabilitado || cargando;
  const fondo = variante === "principal" ? t.accion : variante === "peligro" ? t.alerta : "transparent";
  const color = variante === "secundario" ? t.tinta : variante === "peligro" ? "#ffffff" : t.accionTexto;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled: inactivo, busy: cargando }}
      disabled={inactivo}
      onPress={onPress}
      style={({ pressed }) => [
        estilos.boton,
        { backgroundColor: fondo, borderColor: variante === "secundario" ? t.bordeCampo : fondo },
        pressed && { opacity: 0.8 },
        inactivo && { opacity: 0.5 },
        estilo,
      ]}
    >
      {cargando ? <ActivityIndicator color={color} /> : <Text style={[estilos.texto, { color }]}>{texto}</Text>}
    </Pressable>
  );
}

const estilos = StyleSheet.create({
  boton: {
    minHeight: 48,
    paddingHorizontal: 18,
    borderRadius: 10,
    borderWidth: 1,
    alignItems: "center",
    justifyContent: "center",
  },
  texto: { fontSize: 16, fontWeight: "600" },
});
