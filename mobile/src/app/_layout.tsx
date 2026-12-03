import { Stack } from "expo-router";
import { StatusBar } from "expo-status-bar";
import { useEffect } from "react";
import { useColorScheme } from "react-native";
import { SafeAreaProvider } from "react-native-safe-area-context";
import { cargarPreferenciaIdioma, useTextos } from "@/lib/idioma";
import { cargarPreferenciaTema } from "@/lib/preferenciaTema";
import { ProveedorSesion } from "@/lib/sesion";
import { useTema } from "@/lib/tema";

export default function Layout() {
  const t = useTema();
  const tx = useTextos();
  const oscuro = useColorScheme() === "dark";
  // Aplica el tema y el idioma elegidos en el menú (si se eligieron); mientras tanto, los del teléfono.
  useEffect(() => { cargarPreferenciaTema(); cargarPreferenciaIdioma(); }, []);
  return (
    <SafeAreaProvider>
      <ProveedorSesion>
        <StatusBar style={oscuro ? "light" : "dark"} />
        <Stack
          screenOptions={{
            headerStyle: { backgroundColor: t.superficie },
            headerTintColor: t.tinta,
            headerTitleStyle: { fontWeight: "700" },
            contentStyle: { backgroundColor: t.fondo },
          }}
        >
          <Stack.Screen name="index" options={{ title: tx.pantallas.inventario }} />
          <Stack.Screen name="ingresar" options={{ headerShown: false }} />
          <Stack.Screen name="registro" options={{ presentation: "modal", title: tx.pantallas.registro }} />
          <Stack.Screen name="importar" options={{ presentation: "modal", title: tx.pantallas.importar }} />
        </Stack>
      </ProveedorSesion>
    </SafeAreaProvider>
  );
}
