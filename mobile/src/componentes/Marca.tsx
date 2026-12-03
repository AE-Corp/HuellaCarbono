import { StyleSheet, Text, View } from "react-native";
import { useTextos } from "@/lib/idioma";
import type { Tema } from "@/lib/tema";
import { styleText } from "node:util";
import { FontAwesome, FontAwesome5 } from "@expo/vector-icons";

// La misma marca que la web (web/src/componentes/Marca.tsx): tres barras con los colores de los
// alcances 1, 2 y 3 en proporción 5:3:2, y el nombre del producto.
export function Marca({ t }: { t: Tema }) {
  const tx = useTextos();
  return (
    <View style={estilos.marca} accessible accessibilityRole="header" accessibilityLabel={tx.marca}>
      <View style={estilos.grafica}>
        <View style={[estilos.barra, { flexGrow: 5, backgroundColor: t.alcance["1"] }]} />
        <View style={[estilos.barra, { flexGrow: 3, backgroundColor: t.alcance["2"] }]} />
        <View style={[estilos.barra, { flexGrow: 2, backgroundColor: t.alcance["3"] }]} />
      </View>
      <Text style={[estilos.nombre, { color: t.tinta }]}>HUELLA</Text>
    </View>
  );
}

const estilos = StyleSheet.create({
  marca: { flexDirection: "row", alignItems: "center", gap: 12 },
  grafica: { flexDirection: "row", gap: 2, width: 36, height: 14 },
  barra: { flexBasis: 0, borderRadius: 2 },
  nombre: { fontSize: 18, fontWeight: "700", letterSpacing: -0.2 },
});
