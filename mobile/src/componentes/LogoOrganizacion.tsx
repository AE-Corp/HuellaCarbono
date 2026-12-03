import { useState } from "react";
import { Image, StyleSheet } from "react-native";
import { URL_API } from "@/lib/api";
import { useTextos } from "@/lib/idioma";
import type { Sesion } from "@/lib/tipos";

// Logo de la organización para el encabezado. La imagen la entrega la API con la misma cookie de sesión.
// Sin logo (o si no carga) no ocupa espacio. Lo sube un administrador desde la web, en «Mi cuenta».
export function LogoOrganizacion({ organizacion }: { organizacion: Sesion["organizacion"] }) {
  const tx = useTextos();
  const [fallo, setFallo] = useState<string | null>(null);
  if (!organizacion.logo || fallo === organizacion.logo) return null;
  const logo = organizacion.logo;

  return (
    <Image
      source={{ uri: URL_API + logo }}
      style={estilos.logo}
      resizeMode="contain"
      accessibilityRole="image"
      accessibilityLabel={tx.logo(organizacion.nombre)}
      onError={() => setFallo(logo)}
    />
  );
}

const estilos = StyleSheet.create({
  logo: { width: 32, height: 32, borderRadius: 6, backgroundColor: "#fff" },
});
