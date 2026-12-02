import { Stack } from "expo-router";
import { StatusBar } from "expo-status-bar";
import { useColorScheme } from "react-native";
import { SafeAreaProvider } from "react-native-safe-area-context";
import { ProveedorSesion } from "@/lib/sesion";
import { useTema } from "@/lib/tema";

export default function Layout() {
  const t = useTema();
  const oscuro = useColorScheme() === "dark";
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
          <Stack.Screen name="index" options={{ title: "Inventario" }} />
          <Stack.Screen name="ingresar" options={{ headerShown: false }} />
          <Stack.Screen name="registro" options={{ presentation: "modal", title: "Registro" }} />
        </Stack>
      </ProveedorSesion>
    </SafeAreaProvider>
  );
}
