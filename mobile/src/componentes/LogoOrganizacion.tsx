import { useState } from "react";
import { Image, StyleSheet, View } from "react-native";
import { URL_API } from "@/lib/api";
import { useTextos } from "@/lib/idioma";
import { useTema } from "@/lib/tema";
import type { Sesion } from "@/lib/tipos";

// Logo de la organización para el encabezado. La imagen la entrega la API con la misma cookie de sesión.
// Sin logo cargado (o si no carga) se muestra la marca de Huella. Lo sube un administrador desde la web, en «Mi cuenta».
export function LogoOrganizacion({ organizacion }: { organizacion: Sesion["organizacion"] }) {
  const tx = useTextos();
  const t = useTema();
  const [fallo, setFallo] = useState<string | null>(null);
  const logo = organizacion.logo;

  if (logo && fallo !== logo)
    return (
      <Image
        source={{ uri: URL_API + logo }}
        style={[estilos.recuadro, estilos.imagen]}
        resizeMode="contain"
        accessibilityRole="image"
        accessibilityLabel={tx.logo(organizacion.nombre)}
        onError={() => setFallo(logo)}
      />
    );

  return (
    <View style={[estilos.recuadro, { backgroundColor: t.superficie, borderColor: t.linea, borderRadius: 5 }]}
      accessible accessibilityRole="image" accessibilityLabel={tx.marca}>
      <View style={estilos.grafica}>
        <View style={[estilos.barra, { flexGrow: 5, backgroundColor: t.alcance["1"] }]} />
        <View style={[estilos.barra, { flexGrow: 3, backgroundColor: t.alcance["2"] }]} />
        <View style={[estilos.barra, { flexGrow: 2, backgroundColor: t.alcance["3"] }]} />
      </View>
    </View>
  );
}

const estilos = StyleSheet.create({
  recuadro: { width: 40, height: 40, borderRadius: 5, alignItems: "center", justifyContent: "center", borderWidth: StyleSheet.hairlineWidth },
  imagen: { backgroundColor: "#fff", borderColor: "transparent" },
  grafica: { flexDirection: "row", gap: 2, width: 22, height: 9 },
  barra: { flexBasis: 0, borderRadius: 2 },
});
